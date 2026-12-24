namespace SupplyAdvisor.Core;

/// <summary>One GCSupplyDuty cell: the items a job can be asked for at one level.</summary>
/// <param name="Items">Up to three (item, quantity) choices. The server picks one each day.</param>
public sealed record SupplyDutyCell(int Level, uint JobId, IReadOnlyList<(uint ItemId, int Quantity)> Items);

/// <summary>
/// The GCSupplyDuty table: which items each job can be asked for at each level.
/// The day's pick is server-side; this lists the possibilities and recognises
/// the day's items when the game shows them.
/// </summary>
public sealed class SupplyDuties
{
    private readonly Dictionary<(uint JobId, int Level), SupplyDutyCell> cells = [];
    private readonly Dictionary<uint, (uint JobId, int Quantity)> byItem = [];

    public SupplyDuties(IEnumerable<SupplyDutyCell> cells)
    {
        foreach (var cell in cells.Where(c => c.Items.Count > 0))
        {
            this.cells[(cell.JobId, cell.Level)] = cell;
            foreach (var (itemId, quantity) in cell.Items) byItem.TryAdd(itemId, (cell.JobId, quantity));
        }
    }

    /// <summary>The job whose mission asks for this item, and the usual quantity.</summary>
    public (uint JobId, int Quantity)? Lookup(uint itemId) => byItem.TryGetValue(itemId, out var v) ? v : null;

    /// <summary>
    /// What the job can be asked for at this level: the cell for the level, or
    /// the nearest lower level that has items (a few levels have none).
    /// </summary>
    public SupplyDutyCell? CandidatesFor(uint jobId, int level)
    {
        for (var l = level; l >= 1; l--)
        {
            if (cells.TryGetValue((jobId, l), out var cell)) return cell;
        }
        return null;
    }

    /// <summary>
    /// The level of the cell a job's mission item comes from: the highest one
    /// at or below <paramref name="maxLevel"/> that asks for it. The mission's
    /// rewards follow this level, not the character's. Null when no cell has it.
    /// </summary>
    public int? LevelOf(uint jobId, uint itemId, int maxLevel)
    {
        int? best = null;
        foreach (var cell in cells.Values)
        {
            if (cell.JobId != jobId || cell.Level > maxLevel) continue;
            if (!cell.Items.Any(i => i.ItemId == itemId)) continue;
            if (best is null || cell.Level > best) best = cell.Level;
        }
        return best;
    }

    /// <summary>
    /// Finds the day's missions in text the game is showing (the Timers
    /// window's supply detail, for example). Each string holding a mission
    /// item's name is one job's mission.
    /// </summary>
    /// <remarks>
    /// The day's item is not always from your exact level: the game also
    /// offers items from lower levels (a level-47 Carpenter can get a
    /// level-45 item). So every level up to yours is searched, and when a job
    /// matches more than once the highest level wins.
    /// </remarks>
    /// <param name="texts">Every string the window holds, as plain text.</param>
    /// <param name="levels">Job id → level, for the jobs to look for.</param>
    /// <param name="nameOf">Item names, as the game spells them in the client's language.</param>
    public IReadOnlyList<Mission> MatchInText(
        IEnumerable<string> texts,
        IReadOnlyDictionary<uint, int> levels,
        Func<uint, string?> nameOf)
    {
        var index = NameIndex(nameOf);

        // Each string gives the jobs its item could be the mission for.
        var options = new List<List<(SupplyDutyCell Cell, uint ItemId, int Quantity)>>();
        foreach (var raw in texts)
        {
            var text = raw.Trim();
            if (text.Length == 0) continue;
            // The exact name, or else the longest name the text contains (a
            // shorter one could be part of a longer name).
            var name = index.ContainsKey(text)
                ? text
                : index.Keys.Where(n => text.Contains(n, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(n => n.Length)
                    .FirstOrDefault();
            if (name is null) continue;
            var eligible = index[name]
                .Where(o => levels.TryGetValue(o.Cell.JobId, out var level) && level > 0 && o.Cell.Level <= level)
                .ToList();
            if (eligible.Count > 0) options.Add(eligible);
        }

        // Strings that fit one job first, then the rest go to a job still free.
        var chosen = new Dictionary<uint, (int Level, Mission Mission)>();
        void Take((SupplyDutyCell Cell, uint ItemId, int Quantity) o)
        {
            if (chosen.TryGetValue(o.Cell.JobId, out var known) && known.Level >= o.Cell.Level) return;
            chosen[o.Cell.JobId] = (o.Cell.Level, new Mission(o.Cell.JobId, o.ItemId, o.Quantity));
        }
        foreach (var list in options.Where(l => l.Select(o => o.Cell.JobId).Distinct().Count() == 1))
            Take(list.MaxBy(o => o.Cell.Level));
        foreach (var list in options.Where(l => l.Select(o => o.Cell.JobId).Distinct().Count() > 1))
        {
            var free = list.Where(o => !chosen.ContainsKey(o.Cell.JobId)).ToList();
            if (free.Select(o => o.Cell.JobId).Distinct().Count() == 1) Take(free.MaxBy(o => o.Cell.Level));
        }

        return chosen.Values.Select(c => c.Mission).ToList();
    }

    private Dictionary<string, List<(SupplyDutyCell Cell, uint ItemId, int Quantity)>>? nameIndex;

    /// <summary>Mission item name → every cell that asks for it. Built once.</summary>
    private Dictionary<string, List<(SupplyDutyCell Cell, uint ItemId, int Quantity)>> NameIndex(Func<uint, string?> nameOf)
    {
        if (nameIndex is not null) return nameIndex;
        nameIndex = new Dictionary<string, List<(SupplyDutyCell, uint, int)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in cells.Values)
        {
            foreach (var (itemId, quantity) in cell.Items)
            {
                if (nameOf(itemId) is not { Length: > 0 } name) continue;
                if (!nameIndex.TryGetValue(name, out var list)) nameIndex[name] = list = [];
                list.Add((cell, itemId, quantity));
            }
        }
        return nameIndex;
    }
}

public static class MissionDay
{
    /// <summary>Supply and provisioning missions change every day at 20:00 UTC.</summary>
    public static readonly TimeSpan ResetHourUtc = TimeSpan.FromHours(20);

    /// <summary>The reset that started the current mission day.</summary>
    public static DateTimeOffset Start(DateTimeOffset now)
    {
        var utc = now.ToUniversalTime();
        var today = new DateTimeOffset(utc.Year, utc.Month, utc.Day, 0, 0, 0, TimeSpan.Zero) + ResetHourUtc;
        return utc >= today ? today : today.AddDays(-1);
    }

    public static DateTimeOffset NextReset(DateTimeOffset now) => Start(now).AddDays(1);
}
