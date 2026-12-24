using LevelAdvisor.Core;
using SupplyAdvisor;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

/// <summary>
/// Builds the leveling plans for the window: one per gatherer, and what the
/// day's mission is worth to every job. Rebuilt once a second while the
/// window is open.
/// </summary>
internal sealed class PlanService(Plugin plugin)
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private DateTime lastRun;

    public Dictionary<uint, LevelPlan> Plans { get; private set; } = [];

    /// <summary>The mission each gatherer's plan uses (today's, or one of the possible items).</summary>
    public Dictionary<uint, MissionInput> PlannedMission { get; private set; } = [];

    /// <summary>Every job's mission (today's, or each possible item), with what it's worth.</summary>
    public Dictionary<uint, List<MissionValue>> Missions { get; private set; } = [];

    /// <summary>Average gearset equip level per job.</summary>
    public Dictionary<uint, (double Average, int Pieces)> Gear { get; private set; } = [];

    /// <summary>Units held of each mission item.</summary>
    public Dictionary<uint, int> Held { get; private set; } = [];

    public double Multiplier(uint jobId)
    {
        var config = plugin.Configuration;
        var calibration = config.UseCalibration ? Calibration.Factor(config.Calibration.GetValueOrDefault(jobId)) : 1;
        return calibration * (1 + config.ExtraExpPercent / 100.0);
    }

    public void Refresh() => lastRun = DateTime.MinValue;

    /// <summary>Rebuilds the plans if a second has passed. Call from the UI thread.</summary>
    public void Update()
    {
        if (DateTime.UtcNow - lastRun < Interval) return;
        lastRun = DateTime.UtcNow;
        try
        {
            Build();
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Level Advisor planning failed.");
        }
    }

    private void Build()
    {
        var jobs = plugin.Tracker.Jobs;
        if (jobs.Count == 0) return;
        var data = plugin.Data;
        var config = plugin.Configuration;
        bool CanReach(uint territory) => data.CanReach(territory, GameState.IsAetheryteUnlocked);

        var holdings = GameState.Holdings(false, out _);
        var missions = new Dictionary<uint, List<MissionValue>>();
        foreach (var (jobId, job) in jobs)
        {
            missions[jobId] = plugin.Missions.For(jobId, job.Level)
                .Select(m => LevelPlanner.Value(m, job, data.Exp))
                .ToList();
        }

        var plans = new Dictionary<uint, LevelPlan>();
        var planned = new Dictionary<uint, MissionInput>();
        foreach (var jobId in new[] { Jobs.Miner, Jobs.Botanist, Jobs.Fisher })
        {
            if (!jobs.TryGetValue(jobId, out var job)) continue;
            var options = new PlanOptions(
                Math.Min(job.Level + Math.Max(1, config.LevelsAhead), data.Exp.MaxLevel),
                Multiplier(jobId),
                config.FewerZoneChanges ? 90 : 0,
                CanReach);

            var mission = PickMission(missions[jobId].Select(v => v.Mission).ToList(), job.Level, CanReach);
            if (mission != null) planned[jobId] = mission;
            plans[jobId] = LevelPlanner.Plan(job, data.Nodes, mission,
                mission != null ? holdings.GetValueOrDefault(mission.ItemId) : 0, data.Exp, options);
        }

        Plans = plans;
        PlannedMission = planned;
        Missions = missions;
        Held = missions.Values.SelectMany(v => v).Select(v => v.Mission.ItemId).Distinct()
            .ToDictionary(id => id, id => holdings.GetValueOrDefault(id));
        Gear = Player.GearLevels(data.EquipLevel);
    }

    /// <summary>
    /// Today's mission when known. Until then, one of the possible items you
    /// can gather (they pay the same), so the plan still counts the turn-in.
    /// </summary>
    private MissionInput? PickMission(List<MissionInput> options, int level, Func<uint, bool> canReach)
    {
        if (options.Count == 0) return null;
        if (options.FirstOrDefault(m => m.Known) is { } known) return known;
        return options.FirstOrDefault(m => plugin.Data.Nodes.Any(n =>
                   n.JobId == m.JobId && canReach(n.TerritoryId) &&
                   n.Items.Any(i => i.ItemId == m.ItemId && LevelPlanner.CanGather(n, i, level))))
               ?? options[0];
    }
}
