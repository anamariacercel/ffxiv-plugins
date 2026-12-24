using SupplyAdvisor.Core;

namespace LevelAdvisor.Core;

/// <summary>
/// Plans a gatherer's way from their level to a target: the day's Grand
/// Company provisioning mission first (by far the most EXP for the time), then
/// a run of spots, each used until the level where a better one opens up.
/// </summary>
/// <remarks>
/// EXP per gather comes from the game's GatheringExp table for the item's
/// level, times the multiplier (calibration from your own gathers, food and
/// buffs). Rested EXP adds 50% until it runs out. It's simulated gather by
/// gather, so level-ups and rested running out land where they would in game.
/// </remarks>
public static class LevelPlanner
{
    private const int MaxHints = 3;

    /// <summary>
    /// Node levels are the top of a five-level band (a Lv 25 node holds items
    /// of level 21 to 25), so a node is open from four levels below its own.
    /// </summary>
    public const int NodeBand = 4;

    /// <summary>Fish up to this many levels above you (or the hole) count toward a hole's typical catch.</summary>
    private const int FishAbove = 5;

    /// <summary>Whether you can gather at a spot at all: nodes by their band, fishing holes by their level.</summary>
    public static bool CanUse(Node node, int level) =>
        node.IsFishing ? node.NodeLevel <= level : node.NodeLevel <= level + NodeBand;

    /// <summary>
    /// Whether you can get an item at a spot you can use. On nodes the item's
    /// level is the requirement; fish aren't gated by level (a level-1 hole's
    /// fish are level 2 and up).
    /// </summary>
    public static bool CanGather(Node node, NodeItem item, int level) =>
        CanUse(node, level) && (node.IsFishing || item.Level <= level);

    /// <summary>
    /// What one gather at a spot gives at a level: the item that counts and its
    /// EXP before the multiplier. Nodes: the highest-level item you can gather.
    /// Fishing holes: the middle fish of the usual catch (rare high-level fish
    /// left out), since a cast takes whatever bites. Null when you can't use it.
    /// </summary>
    public static (NodeItem Item, int Exp)? Value(Node node, int level, ExpTable table)
    {
        if (!CanUse(node, level)) return null;
        List<NodeItem> usable;
        if (node.IsFishing)
        {
            var cap = Math.Max(level, node.NodeLevel) + FishAbove;
            usable = node.Items.Where(i => i.Level > 0 && i.Level <= cap).OrderBy(i => i.Level).ToList();
            if (usable.Count == 0) usable = node.Items.Where(i => i.Level > 0).OrderBy(i => i.Level).ToList();
        }
        else
        {
            usable = node.Items.Where(i => i.Level > 0 && i.Level <= level).OrderBy(i => i.Level).ToList();
        }
        if (usable.Count == 0) return null;
        var item = node.IsFishing ? usable[(usable.Count - 1) / 2] : usable[^1];
        var exp = table.GatherExp(item.Level);
        return exp > 0 ? (item, exp) : null;
    }

    /// <summary>The lowest level at which you could get the item at this spot.</summary>
    private static int LevelNeeded(Node node, NodeItem item) =>
        node.IsFishing ? node.NodeLevel : Math.Max(item.Level, node.NodeLevel - NodeBand);

    public static LevelPlan Plan(
        JobState start,
        IReadOnlyList<Node> nodes,
        MissionInput? mission,
        int missionItemsHeld,
        ExpTable table,
        PlanOptions options)
    {
        var target = Math.Clamp(options.TargetLevel, start.Level, table.MaxLevel);
        if (start.Level >= table.MaxLevel)
            return new LevelPlan(start, target, [], start.Level, 0, [], "Already at the level cap.");

        var jobNodes = nodes.Where(n => n.JobId == start.JobId).ToList();
        var steps = new List<PlanStep>();
        var level = start.Level;
        var exp = start.Exp;
        var rested = start.Rested;
        string? problem = null;

        // One gather's EXP: the multiplier, then the rested bonus while it lasts.
        long Gain(int baseExp)
        {
            var gain = (long)Math.Round(baseExp * options.Multiplier);
            var bonus = Math.Min(rested, gain / 2);
            rested -= bonus;
            return gain + bonus;
        }

        if (mission != null)
        {
            var step = PlanMission(mission, missionItemsHeld, jobNodes, level, exp, table, options, Gain);
            steps.Add(step);
            (level, exp) = (step.LevelAfter, step.ExpAfter);
        }

        var hints = new List<LockedSpotHint>();
        Segment? segment = null;
        // Start where the mission's item grows, so the plan stays in that zone if it's as good.
        var missionSpot = steps.OfType<MissionStep>().FirstOrDefault()?.Spot;
        while (level < target)
        {
            var pick = Choose(jobNodes, level, exp, segment?.Node ?? missionSpot, table, options);
            NoteLockedSpot(jobNodes, level, pick?.Exp ?? 0, table, options, hints);
            if (pick is not { } chosen)
            {
                problem = $"No spot you can reach gives EXP at level {level}.";
                break;
            }

            if (segment == null || segment.Node != chosen.Node || segment.Item != chosen.Item)
            {
                if (segment != null) steps.Add(segment.ToStep(level, exp, options));
                segment = new Segment(chosen.Node, chosen.Item, (int)Math.Round(chosen.Exp * options.Multiplier), level, exp);
            }

            // Gather here until the next level (or the target).
            var startLevel = level;
            while (level == startLevel)
            {
                var gain = Gain(chosen.Exp);
                if (gain <= 0)
                {
                    problem = "These gathers give no EXP.";
                    break;
                }
                (level, exp) = table.Add(level, exp, gain);
                segment.Gathers++;
                segment.Gained += gain;
            }
            if (problem != null) break;
        }
        if (segment != null) steps.Add(segment.ToStep(level, exp, options));

        return new LevelPlan(start, target, steps, level, exp, hints, problem);
    }

    /// <summary>What a mission's turn-in is worth to a job, from where it is now.</summary>
    public static MissionValue Value(MissionInput mission, JobState job, ExpTable table)
    {
        var reward = Jobs.IsGatherer(mission.JobId)
            ? table.ProvisioningExp(mission.MissionLevel)
            : table.SupplyExp(mission.MissionLevel);
        return new MissionValue(
            mission,
            job,
            reward,
            table.LevelsGained(job.Level, job.Exp, reward),
            table.LevelsGained(job.Level, job.Exp, reward * 2));
    }

    private static MissionStep PlanMission(
        MissionInput mission,
        int held,
        List<Node> nodes,
        int level,
        long exp,
        ExpTable table,
        PlanOptions options,
        Func<int, long> gain)
    {
        var turnIn = table.ProvisioningExp(mission.MissionLevel);
        var toGather = Math.Max(0, mission.Quantity - held);

        // Where the item grows: a spot you can use, the one with most swings per visit first.
        var withItem = nodes
            .Select(n => (Node: n, Item: n.Items.FirstOrDefault(i => i.ItemId == mission.ItemId)))
            .Where(x => x.Item != null)
            .ToList();
        var usable = withItem
            .Where(x => CanGather(x.Node, x.Item!, level) && options.CanReach(x.Node.TerritoryId))
            .OrderByDescending(x => x.Node.Swings)
            .ThenBy(x => x.Node.Id)
            .FirstOrDefault();

        string? problem = null;
        if (toGather > 0 && usable.Node == null)
        {
            problem = withItem.Count == 0
                ? "Not on regular nodes (timed, hidden or starred): use Supply Advisor or buy it"
                : withItem.All(x => !CanGather(x.Node, x.Item!, level))
                    ? $"Needs level {withItem.Min(x => LevelNeeded(x.Node, x.Item!))}"
                    : "Its zones aren't attuned yet";
        }

        long gatherExp = 0;
        if (problem == null && usable.Item != null)
        {
            var perGather = table.GatherExp(usable.Item.Level);
            for (var i = 0; i < toGather; i++) gatherExp += gain(perGather);
        }

        var total = problem == null ? gatherExp + turnIn : 0;
        var (newLevel, newExp) = table.Add(level, exp, total);
        return new MissionStep(level, exp, newLevel, newExp, total, mission,
            usable.Node, usable.Item, problem, gatherExp, problem == null ? turnIn : 0);
    }

    /// <summary>
    /// The spot to use at a level. With zone changes free, simply the most EXP
    /// per gather. Otherwise zones are compared as a player would: the time to
    /// gain the next few levels in each (at its best node for each level), plus
    /// a teleport for any zone but the current one. Then the best node in the
    /// chosen zone; the node you're at while it's as good.
    /// </summary>
    private static (Node Node, NodeItem Item, int Exp)? Choose(
        List<Node> nodes, int level, long exp, Node? current, ExpTable table, PlanOptions options)
    {
        var open = nodes.Where(n => options.CanReach(n.TerritoryId)).ToList();
        uint? zone = null;
        if (options.ZoneChangeSeconds > 0)
        {
            var best = double.MaxValue;
            foreach (var group in open.GroupBy(n => n.TerritoryId))
            {
                var here = current != null && group.Key == current.TerritoryId;
                var seconds = ZoneSeconds(group.ToList(), level, exp, table, options) + (here ? 0 : options.ZoneChangeSeconds);
                if (seconds < best || (seconds == best && here)) (best, zone) = (seconds, group.Key);
            }
            if (best == double.MaxValue) zone = null;
        }

        (Node Node, NodeItem Item, int Exp)? pick = null;
        foreach (var node in open)
        {
            if (zone is { } z && node.TerritoryId != z) continue;
            if (Value(node, level, table) is not { } v) continue;
            if (pick is not { } b || Better(node, v.Exp, b.Node, b.Exp, current))
                pick = (node, v.Item, v.Exp);
        }
        if (pick is not { } found) return null;

        if (current != null && current != found.Node && current.TerritoryId == found.Node.TerritoryId &&
            Value(current, level, table) is { } kept && kept.Exp >= found.Exp)
            return (current, kept.Item, kept.Exp);
        return found;
    }

    /// <summary>
    /// Seconds to gather through the next few levels in one zone, at its best
    /// node for each level. Levels with no node there count as a dead end.
    /// </summary>
    private static double ZoneSeconds(List<Node> zoneNodes, int level, long exp, ExpTable table, PlanOptions options)
    {
        var total = 0.0;
        var end = Math.Min(level + options.LookAheadLevels, table.MaxLevel);
        for (var l = level; l < end; l++)
        {
            var need = table.ToNext(l) - (l == level ? exp : 0);
            (Node Node, int Exp)? best = null;
            foreach (var node in zoneNodes)
            {
                if (Value(node, l, table) is { } v && (best is not { } b || v.Exp > b.Exp || (v.Exp == b.Exp && node.Swings > b.Node.Swings)))
                    best = (node, v.Exp);
            }
            if (best is not { } found)
            {
                // Nothing here at a later level: you'd have to move then anyway.
                if (l == level) return double.MaxValue;
                total += options.ZoneChangeSeconds;
                break;
            }
            total += Seconds(found.Node, need, found.Exp, options);
        }
        return total;
    }

    /// <summary>Time to gain <paramref name="exp"/> at a spot giving <paramref name="perGather"/> a gather.</summary>
    private static double Seconds(Node node, long exp, int perGather, PlanOptions options)
    {
        var gathers = Math.Ceiling(exp / Math.Max(1, perGather * options.Multiplier));
        return node.IsFishing
            ? gathers * options.SecondsPerCatch
            : gathers * options.SecondsPerGather + Math.Ceiling(gathers / Math.Max(1, node.Swings)) * options.SecondsBetweenNodes;
    }

    private static bool Better(Node node, int exp, Node bestNode, int bestExp, Node? current)
    {
        if (exp != bestExp) return exp > bestExp;
        var here = current != null && node.TerritoryId == current.TerritoryId;
        var bestHere = current != null && bestNode.TerritoryId == current.TerritoryId;
        if (here != bestHere) return here;
        if (node.Swings != bestNode.Swings) return node.Swings > bestNode.Swings;
        return node.Id < bestNode.Id;
    }

    /// <summary>Remembers a clearly better spot in a zone you haven't attuned, once per zone.</summary>
    private static void NoteLockedSpot(
        List<Node> nodes, int level, int bestOpenExp, ExpTable table, PlanOptions options, List<LockedSpotHint> hints)
    {
        if (hints.Count >= MaxHints) return;
        (Node Node, NodeItem Item, int Exp)? best = null;
        foreach (var node in nodes)
        {
            if (options.CanReach(node.TerritoryId) || Value(node, level, table) is not { } v) continue;
            if (best is not { } b || v.Exp > b.Exp) best = (node, v.Item, v.Exp);
        }
        if (best is not { } locked || locked.Exp < bestOpenExp * 1.1) return;
        if (hints.Any(h => h.Spot.TerritoryId == locked.Node.TerritoryId)) return;
        hints.Add(new LockedSpotHint(level, locked.Node, locked.Item,
            (int)Math.Round(locked.Exp * options.Multiplier), (int)Math.Round(bestOpenExp * options.Multiplier)));
    }

    private sealed class Segment(Node node, NodeItem item, int expPerGather, int levelBefore, long expBefore)
    {
        public Node Node { get; } = node;
        public NodeItem Item { get; } = item;
        public int Gathers { get; set; }
        public long Gained { get; set; }

        public GrindStep ToStep(int levelAfter, long expAfter, PlanOptions options)
        {
            var visits = Node.IsFishing ? Gathers : (int)Math.Ceiling(Gathers / (double)Math.Max(1, Node.Swings));
            var seconds = Node.IsFishing
                ? Gathers * options.SecondsPerCatch
                : Gathers * options.SecondsPerGather + visits * options.SecondsBetweenNodes;
            return new GrindStep(levelBefore, expBefore, levelAfter, expAfter, Gained,
                Node, Item, expPerGather, Gathers, visits, seconds / 60);
        }
    }
}
