using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using LevelAdvisor.Core;
using SupplyAdvisor;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

/// <summary>
/// Watches every crafter's and gatherer's EXP. From the gains it keeps EXP
/// per hour, notices a Grand Company turn-in (marks the mission done), and
/// measures what each gather really gives against the EXP table, which the
/// plan uses to correct its gather counts.
/// </summary>
/// <remarks>
/// A gather is matched to its item by what entered the bags around the EXP
/// gain: the item's gathering level gives the expected EXP. Rested bonus is
/// taken out first (the pool drops by the bonus it paid). Gains that match no
/// single gathered item (collectables, quests, leves) aren't measured.
/// </remarks>
internal sealed class ExpTracker : IDisposable
{
    private static readonly TimeSpan ReadInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Items reach the bags a moment before or after the EXP: wait this long to compare.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1.2);

    private readonly Plugin plugin;
    private readonly Dictionary<uint, JobState> last = [];
    private readonly Dictionary<uint, ExpRate> rates = [];
    private DateTime lastRead;
    private DateTime lastCapture;
    private long lastRested;
    private Dictionary<uint, int>? bagsBefore;
    private Pending? pending;
    private bool dirty;
    private DateTime lastSave;

    public ExpTracker(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    /// <summary>Levels and EXP as last read.</summary>
    public IReadOnlyDictionary<uint, JobState> Jobs => last;

    /// <summary>The last gather measured, for the window: job, item, EXP, expected.</summary>
    public (uint JobId, string Item, long Exp, int Expected)? LastMeasured { get; private set; }

    public ExpRate RateFor(uint jobId)
    {
        if (!rates.TryGetValue(jobId, out var rate)) rates[jobId] = rate = new ExpRate(TimeSpan.FromMinutes(15));
        return rate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        if (dirty) plugin.Configuration.Save();
    }

    private void OnUpdate(IFramework framework)
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            last.Clear();
            pending = null;
            bagsBefore = null;
            return;
        }

        try
        {
            var gathering = Plugin.Condition[ConditionFlag.Gathering] || Plugin.Condition[ConditionFlag.Fishing];
            if (pending is { } p && DateTime.UtcNow - p.At >= SettleTime) Measure(p);
            // A snapshot of the bags from before the next gather, taken once gathering starts.
            if (!gathering && pending == null) bagsBefore = null;
            else if (gathering && bagsBefore == null) bagsBefore = GameState.Holdings(false, out _);

            // Measurements come every few seconds while gathering: save them once a minute.
            if (dirty && DateTime.UtcNow - lastSave > TimeSpan.FromMinutes(1))
            {
                plugin.Configuration.Save();
                (dirty, lastSave) = (false, DateTime.UtcNow);
            }

            if (DateTime.UtcNow - lastRead < ReadInterval) return;
            lastRead = DateTime.UtcNow;
            Read(gathering);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Level Advisor EXP tracking failed.");
        }
    }

    private void Read(bool gathering)
    {
        var now = Player.Jobs();
        var rested = Player.Rested;
        var restedDrop = Math.Max(0, lastRested - rested);
        lastRested = rested;
        if (now.Count == 0) return;

        if (last.Count == 0)
        {
            foreach (var (k, v) in now) last[k] = v;
            return;
        }

        var current = Player.CurrentJob;
        foreach (var (jobId, state) in now)
        {
            if (!last.TryGetValue(jobId, out var before))
            {
                last[jobId] = state;
                continue;
            }
            last[jobId] = state;
            var gain = plugin.Data.Exp.Between(before.Level, before.Exp, state.Level, state.Exp);
            if (gain <= 0) continue;

            RateFor(jobId).Add(DateTimeOffset.UtcNow, gain);
            NoticeTurnIn(jobId, before, gain);

            if (gathering && jobId == current && SupplyAdvisor.Core.Jobs.IsGatherer(jobId) && bagsBefore != null)
            {
                if (pending is { } p) Measure(p);
                pending = new Pending(jobId, gain - restedDrop, DateTime.UtcNow, bagsBefore);
            }
        }

        // The missions windows change rarely and matching their text costs more: once a second.
        if (DateTime.UtcNow - lastCapture >= TimeSpan.FromSeconds(1))
        {
            lastCapture = DateTime.UtcNow;
            plugin.Missions.Capture(now.ToDictionary(kv => kv.Key, kv => kv.Value.Level));
        }
    }

    /// <summary>
    /// A gain about the size of today's mission reward, while the Grand
    /// Company window is open, is the turn-in: mark the mission done.
    /// </summary>
    private void NoticeTurnIn(uint jobId, JobState before, long gain)
    {
        if (!GameState.IsAddonVisible(GameState.SupplyListAddon) || plugin.Missions.IsDone(jobId)) return;
        var mission = plugin.Missions.For(jobId, before.Level).FirstOrDefault(m => m.Known);
        if (mission == null) return;
        var reward = LevelPlanner.Value(mission, before, plugin.Data.Exp).RewardExp;
        if (reward > 0 && gain >= reward * 0.9)
        {
            plugin.Missions.SetDone(jobId, true);
            Plugin.Log.Information($"Level Advisor: {SupplyAdvisor.Core.Jobs.Abbrev(jobId)} mission turned in (+{gain:N0} EXP).");
        }
    }

    private void Measure(Pending p)
    {
        pending = null;
        var after = GameState.Holdings(false, out _);
        bagsBefore = after;

        // The one gatherable item that went up is what this gather gave.
        var gathered = after
            .Where(kv => kv.Value > p.Bags.GetValueOrDefault(kv.Key))
            .Select(kv => kv.Key)
            .Where(id => plugin.Data.GatherLevel(id) != null)
            .ToList();
        if (gathered.Count != 1 || p.Gain <= 0) return;

        var itemId = gathered[0];
        var expected = plugin.Data.Exp.GatherExp(plugin.Data.GatherLevel(itemId)!.Value);
        if (expected <= 0) return;
        LastMeasured = (p.JobId, plugin.Data.ItemName(itemId) ?? "", p.Gain, expected);

        var config = plugin.Configuration;
        if (!config.Calibration.TryGetValue(p.JobId, out var samples)) config.Calibration[p.JobId] = samples = [];
        if (Calibration.Add(samples, p.Gain / (double)expected)) dirty = true;
    }

    private sealed record Pending(uint JobId, long Gain, DateTime At, Dictionary<uint, int> Bags);
}
