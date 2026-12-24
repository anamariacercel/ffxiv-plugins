namespace LevelAdvisor.Core;

/// <summary>An item a node or fishing hole gives, as the leveling plan counts it.</summary>
/// <param name="Level">Gathering level of the item: it sets the EXP per gather.</param>
public sealed record NodeItem(uint ItemId, string Name, int Level);

/// <summary>
/// A place to gather: a group of regular mining or botany nodes (they share
/// items and a spot on the map), or a fishing hole. Timed, hidden and starred
/// items are left out: the plan only uses what any gatherer of the level gets.
/// </summary>
/// <param name="Id">GatheringPointBase row for nodes, FishingSpot row for fishing holes.</param>
/// <param name="Area">The area name on the map: Cedarwood, Moraby Bay...</param>
/// <param name="NodeLevel">The level shown on the node: you can't gather below it.</param>
/// <param name="Swings">Gathers per node visit (its integrity).</param>
/// <param name="X">Map coordinates of the spot, when known.</param>
public sealed record Node(
    uint Id,
    uint JobId,
    uint TerritoryId,
    string Zone,
    string Area,
    int NodeLevel,
    IReadOnlyList<NodeItem> Items,
    int Swings,
    float? X,
    float? Y,
    bool IsFishing)
{
    public string Where => Area.Length > 0 && Area != Zone ? $"{Area}, {Zone}" : Zone;

    public string Coords => X is { } x && Y is { } y ? $"({x:0.0}, {y:0.0})" : "";
}

/// <summary>A job's level and EXP right now.</summary>
/// <param name="Exp">EXP into the current level.</param>
/// <param name="Rested">Rested bonus EXP left (gathering gets +50% until it runs out).</param>
public sealed record JobState(uint JobId, int Level, long Exp, long Rested);

/// <summary>Today's Grand Company mission for a job.</summary>
/// <param name="MissionLevel">The level of the mission table cell: the reward follows it.</param>
/// <param name="Known">Read from the game today. False when it's one of the possible items.</param>
public sealed record MissionInput(uint JobId, uint ItemId, string Name, int Quantity, int MissionLevel, bool Known);

/// <summary>How to plan.</summary>
/// <param name="TargetLevel">Plan until this level.</param>
/// <param name="Multiplier">Applied to every gather's EXP: measured calibration × food and other buffs.</param>
/// <param name="ZoneChangeSeconds">
/// What a zone change costs (teleport and loading): only move to a better spot
/// in another zone when it saves more time than this over the next levels.
/// 0 = always move to the best spot.
/// </param>
/// <param name="CanReach">Whether a territory is open to you (an aetheryte there is attuned).</param>
public sealed record PlanOptions(
    int TargetLevel,
    double Multiplier,
    double ZoneChangeSeconds,
    Func<uint, bool> CanReach)
{
    /// <summary>Levels ahead a zone change is weighed over.</summary>
    public int LookAheadLevels { get; init; } = 3;

    /// <summary>Seconds per gather on a mining or botany node.</summary>
    public double SecondsPerGather { get; init; } = 3.5;

    /// <summary>Seconds to get from one node to the next.</summary>
    public double SecondsBetweenNodes { get; init; } = 15;

    /// <summary>Seconds per fish, cast to catch.</summary>
    public double SecondsPerCatch { get; init; } = 30;
}

public abstract record PlanStep(int LevelBefore, long ExpBefore, int LevelAfter, long ExpAfter, long ExpGained);

/// <summary>Gather the day's provisioning item and turn it in.</summary>
/// <param name="Spot">Where to gather it; null when you can't.</param>
/// <param name="Problem">Why you can't gather it now, when you can't.</param>
/// <param name="GatherExp">EXP from gathering the items themselves.</param>
/// <param name="TurnInExp">EXP for an NQ turn-in. HQ pays double.</param>
public sealed record MissionStep(
    int LevelBefore, long ExpBefore, int LevelAfter, long ExpAfter, long ExpGained,
    MissionInput Mission,
    Node? Spot,
    NodeItem? Item,
    string? Problem,
    long GatherExp,
    long TurnInExp)
    : PlanStep(LevelBefore, ExpBefore, LevelAfter, ExpAfter, ExpGained);

/// <summary>Gather at one spot until a level, then move on.</summary>
/// <param name="Item">The item that gives the EXP there (the highest level you can gather).</param>
/// <param name="ExpPerGather">At the start of the step, with the multiplier, before rested.</param>
/// <param name="Visits">Node visits (gathers ÷ swings per node); fishing: casts.</param>
public sealed record GrindStep(
    int LevelBefore, long ExpBefore, int LevelAfter, long ExpAfter, long ExpGained,
    Node Spot,
    NodeItem Item,
    int ExpPerGather,
    int Gathers,
    int Visits,
    double Minutes)
    : PlanStep(LevelBefore, ExpBefore, LevelAfter, ExpAfter, ExpGained);

/// <summary>A better spot you can't reach yet: attune an aetheryte there.</summary>
public sealed record LockedSpotHint(int Level, Node Spot, NodeItem Item, int ExpPerGather, int BestOpenExpPerGather);

public sealed record LevelPlan(
    JobState Start,
    int TargetLevel,
    IReadOnlyList<PlanStep> Steps,
    int FinalLevel,
    long FinalExp,
    IReadOnlyList<LockedSpotHint> Hints,
    string? Problem)
{
    public int TotalGathers => Steps.Sum(s => s switch
    {
        GrindStep g => g.Gathers,
        MissionStep m => m.Spot != null ? m.Mission.Quantity : 0,
        _ => 0,
    });

    public double TotalMinutes => Steps.OfType<GrindStep>().Sum(g => g.Minutes);
}

/// <summary>A crafter's (or gatherer's) mission, with what it is worth to them.</summary>
/// <param name="RewardExp">NQ turn-in EXP. HQ pays double.</param>
/// <param name="LevelsNq">Levels the NQ turn-in gives from where they are.</param>
public sealed record MissionValue(
    MissionInput Mission,
    JobState Job,
    long RewardExp,
    double LevelsNq,
    double LevelsHq);
