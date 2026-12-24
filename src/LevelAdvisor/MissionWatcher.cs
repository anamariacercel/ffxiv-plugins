using LevelAdvisor.Core;
using SupplyAdvisor;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

/// <summary>
/// Learns the day's Grand Company supply and provisioning missions whenever
/// the game shows them (the Grand Company supply window, or the Timers
/// window's supply detail), as Supply Advisor does, and remembers them per
/// character until the 20:00 UTC reset.
/// </summary>
internal sealed class MissionWatcher(Plugin plugin)
{
    /// <summary>Today's missions for the logged-in character, or null when not seen yet today.</summary>
    public SavedDay? Today()
    {
        if (!Plugin.PlayerState.IsLoaded) return null;
        return plugin.Configuration.Missions.TryGetValue(Plugin.PlayerState.ContentId, out var saved) &&
               saved.Day == MissionDay.Start(DateTimeOffset.UtcNow)
            ? saved
            : null;
    }

    /// <summary>
    /// The mission to plan for a job: today's when known (null once turned in),
    /// else the possible items at its level, best reward first.
    /// </summary>
    public IReadOnlyList<MissionInput> For(uint jobId, int level)
    {
        var today = Today();
        if (today?.Done.Contains(jobId) == true) return [];
        if (today?.Items.FirstOrDefault(m => m.JobId == jobId) is { } known)
        {
            var missionLevel = plugin.Data.Duties.LevelOf(jobId, known.ItemId, level) ?? level;
            return [new MissionInput(jobId, known.ItemId, NameOf(known.ItemId), known.Quantity, missionLevel, true)];
        }
        if (plugin.Data.Duties.CandidatesFor(jobId, level) is not { } cell) return [];
        return cell.Items
            .Select(i => new MissionInput(jobId, i.ItemId, NameOf(i.ItemId), i.Quantity, cell.Level, false))
            .ToList();
    }

    public bool IsDone(uint jobId) => Today()?.Done.Contains(jobId) == true;

    public void SetDone(uint jobId, bool done)
    {
        var today = TodayOrNew();
        if (done) today.Done.Add(jobId);
        else today.Done.Remove(jobId);
        plugin.Configuration.Save();
    }

    /// <summary>Reads the missions if a window showing them is open. Call from the framework thread.</summary>
    public void Capture(IReadOnlyDictionary<uint, int> levels)
    {
        var duties = plugin.Data.Duties;
        if (GameState.SupplyWindowItems() is { Count: > 0 } items)
        {
            var missions = new List<Mission>();
            var gatherers = new Queue<uint>([Jobs.Miner, Jobs.Botanist, Jobs.Fisher]);
            foreach (var (itemId, quantity, provisioning) in items)
            {
                // The agent lists provisioning as Miner, Botanist, Fisher; prefer the mission table's answer.
                var fallback = provisioning && gatherers.Count > 0 ? gatherers.Dequeue() : 0u;
                var jobId = duties.Lookup(itemId)?.JobId ?? fallback;
                if (jobId != 0) missions.Add(new Mission(jobId, itemId, quantity));
            }
            Store(missions, replace: true);
            return;
        }

        if (GameState.TimersDetailTexts() is { Count: > 0 } texts)
        {
            var missions = duties.MatchInText(texts, levels, plugin.Data.ItemName);
            if (missions.Count > 0) Store(missions, replace: false);
        }
    }

    private string NameOf(uint itemId) => plugin.Data.ItemName(itemId) ?? $"Item #{itemId}";

    /// <summary>
    /// The Grand Company window lists every job, so it replaces what was
    /// known; the Timers window only fills in jobs not known yet.
    /// </summary>
    private void Store(IReadOnlyList<Mission> missions, bool replace)
    {
        var today = TodayOrNew();
        var known = today.Items.ToDictionary(m => m.JobId);
        var changed = false;
        foreach (var m in missions)
        {
            if (known.TryGetValue(m.JobId, out var old))
            {
                if (!replace || (old.ItemId == m.ItemId && old.Quantity == m.Quantity)) continue;
                old.ItemId = m.ItemId;
                old.Quantity = m.Quantity;
            }
            else
            {
                today.Items.Add(new SavedMission { JobId = m.JobId, ItemId = m.ItemId, Quantity = m.Quantity });
            }
            changed = true;
        }
        if (!changed) return;
        plugin.Configuration.Save();
        Plugin.Log.Information($"Level Advisor: {missions.Count} Grand Company mission(s) read.");
    }

    private SavedDay TodayOrNew()
    {
        if (Today() is { } today) return today;
        var fresh = new SavedDay { Day = MissionDay.Start(DateTimeOffset.UtcNow) };
        plugin.Configuration.Missions[Plugin.PlayerState.ContentId] = fresh;
        return fresh;
    }
}
