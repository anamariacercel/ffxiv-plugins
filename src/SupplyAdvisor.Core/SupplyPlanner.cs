namespace SupplyAdvisor.Core;

/// <summary>
/// Turns the day's supply and provisioning missions into a shopping list: the
/// crafts to make, walked down the recipe tree until every branch ends in
/// something to gather (or buy), minus what is already in your bags.
/// </summary>
public static class SupplyPlanner
{
    /// <summary>Recipe trees in the game are a few levels deep; this only guards against bad data.</summary>
    private const int MaxDepth = 12;

    public static SupplyPlan Plan(IEnumerable<Mission> missions, IItemFacts facts, Character character)
    {
        var walk = new Walk(facts, character);
        var missionLines = new List<MissionLine>();
        foreach (var mission in missions)
        {
            var info = facts.Get(mission.ItemId);
            missionLines.Add(new MissionLine(
                mission,
                info?.Name ?? $"Item #{mission.ItemId}",
                Jobs.IsCrafter(mission.JobId),
                character.Held(mission.ItemId)));
            walk.Need(mission.ItemId, mission.Quantity, mission.JobId, depth: 0);
        }
        return walk.Result(missionLines);
    }

    /// <summary>
    /// Picks where to gather an item: a spot you can use if there is one,
    /// preferring regular nodes over timed, visible over hidden, unstarred over
    /// starred, then the lowest level.
    /// </summary>
    public static (GatherSpot Spot, GatherIssue Issues) BestSpot(IReadOnlyList<GatherSpot> spots, Character character)
    {
        if (spots.Count == 0) throw new ArgumentException("No spots to choose from.", nameof(spots));
        return spots
            .Select(s => (Spot: s, Issues: IssuesAt(s, character)))
            .OrderBy(x => (x.Issues & GatherIssue.Blocking) != 0)
            .ThenBy(x => BitCount(x.Issues & GatherIssue.Blocking))
            .ThenBy(x => x.Issues.HasFlag(GatherIssue.Timed))
            .ThenBy(x => x.Issues.HasFlag(GatherIssue.Hidden))
            .ThenBy(x => x.Issues.HasFlag(GatherIssue.Starred))
            .ThenBy(x => x.Spot.Level)
            .First();
    }

    public static GatherIssue IssuesAt(GatherSpot spot, Character character)
    {
        var issues = GatherIssue.None;
        var level = character.LevelOf(spot.JobId);
        if (level <= 0) issues |= GatherIssue.JobLocked;
        else if (level < spot.Level) issues |= GatherIssue.LevelTooLow;
        if (character.Zone(spot.TerritoryId) == ZoneAccess.Locked) issues |= GatherIssue.ZoneLocked;
        if (spot.IsTimed) issues |= GatherIssue.Timed;
        if (spot.IsHidden) issues |= GatherIssue.Hidden;
        if (spot.Stars > 0) issues |= GatherIssue.Starred;
        return issues;
    }

    /// <summary>
    /// The recipe to use for an item: the mission job's own when there is one,
    /// else one you have the level for, else the lowest level.
    /// </summary>
    public static Recipe? ChooseRecipe(IReadOnlyList<Recipe> recipes, uint? preferredJob, Character character)
    {
        if (recipes.Count == 0) return null;
        IEnumerable<Recipe> pool = recipes;
        if (preferredJob is { } job && recipes.Any(r => r.JobId == job)) pool = recipes.Where(r => r.JobId == job);
        return pool
            .OrderBy(r => character.LevelOf(r.JobId) < r.Level)
            .ThenBy(r => r.Level)
            .ThenBy(r => r.RecipeId)
            .First();
    }

    private static int BitCount(GatherIssue issues)
    {
        var n = 0;
        for (var v = (int)issues; v != 0; v &= v - 1) n++;
        return n;
    }

    /// <summary>One pass down the recipe trees, sharing a single pool of held items.</summary>
    private sealed class Walk(IItemFacts facts, Character character)
    {
        // What's left in your bags after earlier branches took their share,
        // plus leftovers from crafts that make more than one.
        private readonly Dictionary<uint, int> pool = new(character.Holdings);
        private readonly Dictionary<uint, int> covered = [];
        private readonly Dictionary<uint, int> gather = [];
        private readonly Dictionary<uint, int> other = [];
        private readonly Dictionary<uint, (Recipe Recipe, int Crafts, int Depth)> crafts = [];
        private readonly List<uint> order = [];

        public void Need(uint itemId, int quantity, uint? preferredJob, int depth)
        {
            if (quantity <= 0 || itemId == 0) return;

            var take = Math.Min(pool.GetValueOrDefault(itemId), quantity);
            if (take > 0)
            {
                pool[itemId] -= take;
                quantity -= take;
                // Leftovers from an earlier craft are part of the plan, not your bags:
                // only count units that were really held.
                var fromBags = Math.Min(take, character.Held(itemId) - covered.GetValueOrDefault(itemId));
                if (fromBags > 0) covered[itemId] = covered.GetValueOrDefault(itemId) + fromBags;
            }
            if (quantity == 0) return;
            Remember(itemId);

            var info = facts.Get(itemId);
            if (info is null || depth > MaxDepth)
            {
                Add(other, itemId, quantity);
                return;
            }

            // Gather what can be gathered, even when a recipe exists too.
            if (info.Spots.Count > 0)
            {
                Add(gather, itemId, quantity);
                return;
            }

            var recipe = ChooseRecipe(info.Recipes, preferredJob, character);
            if (recipe is null)
            {
                Add(other, itemId, quantity);
                return;
            }

            var yield = Math.Max(1, recipe.Yield);
            var count = (quantity + yield - 1) / yield;
            var spare = count * yield - quantity;
            if (spare > 0) pool[itemId] = pool.GetValueOrDefault(itemId) + spare;

            crafts[itemId] = crafts.TryGetValue(itemId, out var known)
                ? (known.Recipe, known.Crafts + count, Math.Max(known.Depth, depth))
                : (recipe, count, depth);

            foreach (var ingredient in recipe.Ingredients)
                Need(ingredient.ItemId, ingredient.Amount * count, null, depth + 1);
        }

        public SupplyPlan Result(IReadOnlyList<MissionLine> missions)
        {
            string Name(uint id) => facts.Get(id)?.Name ?? $"Item #{id}";

            var gatherLines = new List<GatherLine>();
            var crystalLines = new List<GatherLine>();
            foreach (var id in order.Where(gather.ContainsKey))
            {
                var info = facts.Get(id)!;
                var (spot, issues) = BestSpot(info.Spots, character);
                var line = new GatherLine(
                    id,
                    info.Name,
                    gather[id],
                    spot,
                    character.LevelOf(spot.JobId),
                    issues,
                    info.SoldByVendor,
                    info.Spots.Where(s => s != spot).Distinct().ToList());
                (info.IsCrystal ? crystalLines : gatherLines).Add(line);
            }

            var otherLines = order
                .Where(other.ContainsKey)
                .Select(id => new OtherLine(id, Name(id), other[id], facts.Get(id)?.SoldByVendor ?? false))
                .ToList();

            var deepest = crafts.Count == 0 ? 0 : crafts.Values.Max(c => c.Depth);
            var craftLines = crafts
                .Select(kv =>
                {
                    var (recipe, count, depth) = kv.Value;
                    return new CraftLine(
                        recipe.RecipeId,
                        kv.Key,
                        Name(kv.Key),
                        recipe.JobId,
                        recipe.Level,
                        character.LevelOf(recipe.JobId),
                        count,
                        count * Math.Max(1, recipe.Yield),
                        deepest - depth + 1,
                        facts.Get(kv.Key)?.SoldByVendor ?? false);
                })
                .OrderBy(c => c.Step)
                .ThenBy(c => c.JobId)
                .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var coveredLines = covered
                .Select(kv => new CoveredLine(kv.Key, Name(kv.Key), kv.Value, character.Held(kv.Key)))
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new SupplyPlan(
                missions,
                Sort(gatherLines),
                Sort(crystalLines),
                otherLines.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase).ToList(),
                craftLines,
                coveredLines);
        }

        /// <summary>Gatherable first, then by job, zone and level, so one trip covers a zone.</summary>
        private static List<GatherLine> Sort(List<GatherLine> lines) => lines
            .OrderBy(l => !l.CanGather)
            .ThenBy(l => l.Spot.JobId)
            .ThenBy(l => l.Spot.Zone, StringComparer.OrdinalIgnoreCase)
            .ThenBy(l => l.Spot.Level)
            .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        private void Remember(uint itemId)
        {
            if (!gather.ContainsKey(itemId) && !other.ContainsKey(itemId) && !crafts.ContainsKey(itemId))
                order.Add(itemId);
        }

        private static void Add(Dictionary<uint, int> into, uint itemId, int quantity) =>
            into[itemId] = into.GetValueOrDefault(itemId) + quantity;
    }
}
