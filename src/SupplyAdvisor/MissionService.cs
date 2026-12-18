using Dalamud.Plugin.Services;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Learns the day's missions whenever the game shows them (the Grand Company
/// supply window, or the Timers window's supply detail), remembers them per
/// character until the 20:00 UTC reset, and keeps the plan up to date while
/// the main window is open.
/// </summary>
internal sealed class MissionService : IDisposable
{
    public const string FromSupplyWindow = "Grand Company window";
    public const string FromTimers = "Timers window";

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly IFramework framework;
    private readonly Plugin plugin;
    private DateTime lastRun;

    public MissionService(IFramework framework, Plugin plugin)
    {
        this.framework = framework;
        this.plugin = plugin;
        framework.Update += OnUpdate;
    }

    /// <summary>Set by the main window: the plan is only rebuilt while someone looks at it.</summary>
    public bool Planning { get; set; }

    public SupplyPlan Plan { get; private set; } = SupplyPlan.Empty;

    /// <summary>ClassJob id → level for the crafters and gatherers you've unlocked.</summary>
    public IReadOnlyDictionary<uint, int> Levels { get; private set; } = new Dictionary<uint, int>();

    public bool SaddlebagLoaded { get; private set; }

    /// <summary>Units held per item, from the last plan.</summary>
    public IReadOnlyDictionary<uint, int> Holdings { get; private set; } = new Dictionary<uint, int>();

    /// <summary>The missions in the plan, after skipped and done jobs are taken out.</summary>
    public IReadOnlyList<Mission> Planned { get; private set; } = [];

    /// <summary>Today's missions for the logged-in character, or null when not seen yet today.</summary>
    public SavedMissions? Today()
    {
        if (!Plugin.PlayerState.IsLoaded) return null;
        return plugin.Configuration.Missions.TryGetValue(Plugin.PlayerState.ContentId, out var saved) &&
               saved.Day == MissionDay.Start(DateTimeOffset.UtcNow)
            ? saved
            : null;
    }

    /// <summary>What each job could be asked for at its level: the day's pick is one of these.</summary>
    public IReadOnlyList<Mission> Candidates() => Levels
        .Where(kv => kv.Value > 0)
        .SelectMany(kv => plugin.Facts.Duties.CandidatesFor(kv.Key, kv.Value)?.Items
                              .Select(i => new Mission(kv.Key, i.ItemId, i.Quantity)) ?? [])
        .ToList();

    public void Refresh() => lastRun = DateTime.MinValue;

    public void Dispose() => framework.Update -= OnUpdate;

    /// <summary>Marks a job's mission as turned in (or not) for today.</summary>
    public void SetDone(uint jobId, bool done)
    {
        var today = TodayOrNew();
        if (done) today.Done.Add(jobId);
        else today.Done.Remove(jobId);
        plugin.Configuration.Save();
        Refresh();
    }

    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow - lastRun < Interval) return;
        lastRun = DateTime.UtcNow;
        if (!Plugin.PlayerState.IsLoaded) return;

        try
        {
            Levels = plugin.ReadLevels();
            Capture();
            if (Planning) Replan();
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Supply Advisor update failed.");
        }
    }

    private void Capture()
    {
        var duties = plugin.Facts.Duties;

        if (GameState.SupplyWindowItems() is { Count: > 0 } items)
        {
            var missions = new List<Mission>();
            var gatherers = new Queue<uint>([Jobs.Miner, Jobs.Botanist, Jobs.Fisher]);
            foreach (var (itemId, quantity, provisioning) in items)
            {
                // The agent lists provisioning as Miner, Botanist, Fisher; prefer the
                // mission table's own answer and fall back to that order.
                var fallback = provisioning
                    ? gatherers.Count > 0 ? gatherers.Dequeue() : 0
                    : plugin.Facts.Get(itemId)?.Recipes.FirstOrDefault()?.JobId ?? 0;
                var jobId = duties.Lookup(itemId)?.JobId ?? fallback;
                if (jobId != 0) missions.Add(new Mission(jobId, itemId, quantity));
            }
            Store(missions, FromSupplyWindow, replace: true);
            return;
        }

        if (GameState.TimersDetailTexts() is { Count: > 0 } texts)
        {
            var missions = duties.MatchInText(texts, Levels, plugin.Facts.NameOf);
            if (missions.Count > 0) Store(missions, FromTimers, replace: false);
        }
    }

    /// <summary>
    /// Saves the day's missions. The Grand Company window lists every job, so
    /// it replaces what was known; the Timers window only fills in jobs not
    /// known yet.
    /// </summary>
    private void Store(IReadOnlyList<Mission> missions, string source, bool replace)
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

        if (!changed && today.Source.Length > 0) return;
        if (replace || today.Source.Length == 0) today.Source = source;
        today.SeenAt = DateTimeOffset.UtcNow;
        plugin.Configuration.Save();
        Plugin.Log.Information($"Supply Advisor: {missions.Count} mission(s) read from the {source}.");
    }

    private SavedMissions TodayOrNew()
    {
        if (Today() is { } today) return today;
        var fresh = new SavedMissions { Day = MissionDay.Start(DateTimeOffset.UtcNow) };
        plugin.Configuration.Missions[Plugin.PlayerState.ContentId] = fresh;
        return fresh;
    }

    private void Replan()
    {
        var config = plugin.Configuration;
        var today = Today();

        IEnumerable<Mission> missions = today is { Items.Count: > 0 }
            ? today.Items.Select(m => new Mission(m.JobId, m.ItemId, m.Quantity))
            : config.PlanAllCandidates ? Candidates() : [];

        Planned = missions
            .Where(m => Levels.GetValueOrDefault(m.JobId) > 0)
            .Where(m => !config.SkippedJobs.Contains(m.JobId))
            .Where(m => today is null || !today.Done.Contains(m.JobId))
            .OrderBy(m => Array.IndexOf(Jobs.DisplayOrder, m.JobId))
            .ToList();

        var holdings = GameState.Holdings(config.CountArmoury, out var saddlebagLoaded);
        SaddlebagLoaded = saddlebagLoaded;
        Holdings = holdings;
        var character = new Character(
            Levels,
            holdings,
            territory => plugin.Facts.Access(territory, GameState.IsAetheryteUnlocked));
        Plan = SupplyPlanner.Plan(Planned, plugin.Facts, character);
    }
}
