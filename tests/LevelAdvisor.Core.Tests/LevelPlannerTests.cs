using LevelAdvisor.Core;
using SupplyAdvisor.Core;

namespace LevelAdvisor.Core.Tests;

public class LevelPlannerTests
{
    // A tiny game: 1,000 EXP per level, 100 EXP per gather per item level, cap 10.
    private static readonly ExpTable Table = new(
        Enumerable.Range(0, 11).Select(_ => 1000L).ToList(),
        Enumerable.Range(0, 11).Select(l => l * 100).ToList(),
        Enumerable.Range(0, 11).Select(l => (l * 500L, l * 1000L)).ToList(),
        maxLevel: 10);

    private const uint ZoneA = 1;
    private const uint ZoneB = 2;
    private const uint ZoneLocked = 3;

    private static Node Mine(uint id, uint zone, int nodeLevel, params (uint Item, int Level)[] items) =>
        new(id, Jobs.Miner, zone, $"Zone {zone}", $"Area {id}", nodeLevel,
            items.Select(i => new NodeItem(i.Item, $"Item {i.Item}", i.Level)).ToList(), 4, 10, 10, false);

    private static PlanOptions Options(int target, double zoneChangeSeconds = 0, double multiplier = 1) =>
        new(target, multiplier, zoneChangeSeconds, zone => zone != ZoneLocked);

    [Fact]
    public void Exp_carries_over_level_ups_and_stops_at_the_cap()
    {
        Assert.Equal((3, 500L), Table.Add(1, 500, 2000));
        Assert.Equal((10, 0L), Table.Add(9, 0, 5000));
        Assert.Equal(2500, Table.Between(1, 500, 3, 1000));
        Assert.Equal(0, Table.Between(3, 0, 2, 0));
        Assert.Equal(1.5, Table.LevelsGained(1, 500, 1500), 3);
    }

    [Fact]
    public void Uses_the_best_spot_until_a_better_one_opens_then_moves()
    {
        var nodes = new[]
        {
            Mine(10, ZoneA, 1, (100, 1), (101, 2)),
            Mine(20, ZoneB, 3, (200, 3)),
        };
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 1, 0, 0), nodes, null, 0, Table, Options(4));

        var steps = plan.Steps.Cast<GrindStep>().ToList();
        Assert.Equal(3, steps.Count);
        Assert.Equal((1, 2, 100u), (steps[0].LevelBefore, steps[0].LevelAfter, steps[0].Item.ItemId));
        Assert.Equal(10, steps[0].Gathers); // 1,000 EXP at 100 a gather
        Assert.Equal((2, 3, 101u), (steps[1].LevelBefore, steps[1].LevelAfter, steps[1].Item.ItemId));
        Assert.Equal(5, steps[1].Gathers);
        Assert.Equal(ZoneB, steps[2].Spot.TerritoryId);
        Assert.Equal(4, plan.FinalLevel);
        Assert.Null(plan.Problem);
    }

    [Fact]
    public void Changes_zone_only_when_it_saves_more_time_than_the_teleport()
    {
        var nodes = new[]
        {
            Mine(10, ZoneA, 1, (100, 1), (101, 4)),
            Mine(20, ZoneB, 5, (200, 5)),
        };
        // At 5, zone B pays 500 a gather against 400 here, but the 800 EXP left to 6 take
        // two gathers either way: nothing saved, so not worth a 90-second teleport...
        var stay = LevelPlanner.Plan(new JobState(Jobs.Miner, 4, 0, 0), nodes, null, 0, Table, Options(6, zoneChangeSeconds: 90));
        var step = Assert.Single(stay.Steps.Cast<GrindStep>());
        Assert.Equal(ZoneA, step.Spot.TerritoryId);
        Assert.Equal(6, stay.FinalLevel);

        // ...but with teleports counted as free, move as soon as zone B is better.
        var move = LevelPlanner.Plan(new JobState(Jobs.Miner, 4, 0, 0), nodes, null, 0, Table, Options(6));
        Assert.Equal(ZoneB, move.Steps.Cast<GrindStep>().Last().Spot.TerritoryId);
    }

    [Fact]
    public void Starts_in_the_mission_zone_when_it_is_as_good()
    {
        var nodes = new[]
        {
            Mine(10, ZoneA, 1, (100, 3)),
            Mine(20, ZoneB, 1, (150, 3), (200, 3)),
        };
        var mission = new MissionInput(Jobs.Miner, 150, "Item 150", 1, 3, true);
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 3, 0, 0), nodes, mission, 0, Table, Options(9));

        Assert.All(plan.Steps.OfType<GrindStep>(), s => Assert.Equal(ZoneB, s.Spot.TerritoryId));
    }

    [Fact]
    public void Skips_zones_you_cannot_reach_and_hints_at_them()
    {
        var nodes = new[]
        {
            Mine(10, ZoneA, 1, (100, 2)),
            Mine(30, ZoneLocked, 1, (300, 5)),
        };
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 5, 0, 0), nodes, null, 0, Table, Options(6));

        Assert.All(plan.Steps.Cast<GrindStep>(), s => Assert.Equal(ZoneA, s.Spot.TerritoryId));
        var hint = Assert.Single(plan.Hints);
        Assert.Equal(ZoneLocked, hint.Spot.TerritoryId);
        Assert.Equal((500, 200), (hint.ExpPerGather, hint.BestOpenExpPerGather));
    }

    [Fact]
    public void Rested_exp_adds_half_until_it_runs_out()
    {
        var nodes = new[] { Mine(10, ZoneA, 1, (100, 5)) };
        // 500 a gather; 500 rested gives +250 on two gathers. 1,000 EXP: two rested gathers (1,500) level up.
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 5, 0, 500), nodes, null, 0, Table, Options(6));

        var step = Assert.Single(plan.Steps.Cast<GrindStep>());
        Assert.Equal(2, step.Gathers);
        Assert.Equal(1500, step.ExpGained);
    }

    [Fact]
    public void Multiplier_scales_gathers()
    {
        var nodes = new[] { Mine(10, ZoneA, 1, (100, 5)) };
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 5, 0, 0), nodes, null, 0, Table, Options(6, multiplier: 2));

        Assert.Equal(1, Assert.Single(plan.Steps.Cast<GrindStep>()).Gathers);
    }

    [Fact]
    public void Provisioning_mission_comes_first_with_its_gathers_and_turn_in()
    {
        var nodes = new[] { Mine(10, ZoneA, 1, (100, 2), (150, 3)) };
        var mission = new MissionInput(Jobs.Miner, 150, "Item 150", 3, 3, true);
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 3, 0, 0), nodes, mission, 1, Table, Options(10));

        var step = Assert.IsType<MissionStep>(plan.Steps[0]);
        Assert.Null(step.Problem);
        Assert.Equal(10u, step.Spot!.Id);
        Assert.Equal(2 * 300, step.GatherExp); // two still to gather, 300 each
        Assert.Equal(3000, step.TurnInExp);
        Assert.Equal((6, 600L), (step.LevelAfter, step.ExpAfter));
        Assert.Equal(6, plan.Steps[1].LevelBefore);
    }

    [Fact]
    public void Mission_you_cannot_gather_says_why_and_adds_nothing()
    {
        var nodes = new[] { Mine(10, ZoneA, 5, (150, 5)) };
        var mission = new MissionInput(Jobs.Miner, 150, "Item 150", 3, 3, true);
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 3, 0, 0), nodes, mission, 0, Table, Options(3));

        var step = Assert.IsType<MissionStep>(Assert.Single(plan.Steps));
        Assert.Equal("Needs level 5", step.Problem);
        Assert.Equal(0, step.ExpGained);
    }

    [Fact]
    public void Mission_already_in_your_bags_still_counts()
    {
        var mission = new MissionInput(Jobs.Miner, 999, "Item 999", 3, 3, true);
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 3, 0, 0), [], mission, 3, Table, Options(3));

        var step = Assert.IsType<MissionStep>(Assert.Single(plan.Steps));
        Assert.Null(step.Problem);
        Assert.Equal(3000, step.TurnInExp);
    }

    [Fact]
    public void Fishing_counts_the_middle_fish_and_one_cast_per_gather()
    {
        var hole = new Node(5, Jobs.Fisher, ZoneA, "Zone", "Hole", 1,
            [new NodeItem(1, "a", 1), new NodeItem(2, "b", 3), new NodeItem(3, "c", 5), new NodeItem(4, "big", 30)],
            1, null, null, true);

        Assert.Equal(2u, LevelPlanner.Value(hole, 5, Table)!.Value.Item.ItemId);
        var plan = LevelPlanner.Plan(new JobState(Jobs.Fisher, 5, 0, 0), [hole], null, 0, Table, Options(6));
        var step = Assert.Single(plan.Steps.Cast<GrindStep>());
        Assert.Equal(step.Gathers, step.Visits);
    }

    [Fact]
    public void Fishing_holes_count_fish_above_your_level()
    {
        // Level-1 holes only have fish of level 2 and up: they still give EXP at level 1.
        var hole = new Node(5, Jobs.Fisher, ZoneA, "Zone", "Hole", 1,
            [new NodeItem(1, "a", 2), new NodeItem(2, "b", 3), new NodeItem(3, "c", 4), new NodeItem(4, "big", 21)],
            1, null, null, true);

        Assert.Equal(2u, LevelPlanner.Value(hole, 1, Table)!.Value.Item.ItemId);
        Assert.Null(LevelPlanner.Value(hole with { NodeLevel = 5 }, 1, Table));
    }

    [Fact]
    public void Nodes_open_four_levels_below_their_own_for_items_at_your_level()
    {
        // A Lv 5 node holds items of level 1 to 5: a level-1 gatherer uses it for the level-1 item.
        var node = Mine(10, ZoneA, 5, (100, 1), (101, 5));
        Assert.Equal(100u, LevelPlanner.Value(node, 1, Table)!.Value.Item.ItemId);
        Assert.Equal(101u, LevelPlanner.Value(node, 5, Table)!.Value.Item.ItemId);
        Assert.Null(LevelPlanner.Value(Mine(11, ZoneA, 10, (100, 1)), 5, Table));
    }

    [Fact]
    public void Nodes_above_your_level_are_not_used()
    {
        var nodes = new[] { Mine(10, ZoneA, 8, (100, 1)) };
        var plan = LevelPlanner.Plan(new JobState(Jobs.Miner, 3, 0, 0), nodes, null, 0, Table, Options(4));

        Assert.Empty(plan.Steps);
        Assert.NotNull(plan.Problem);
    }

    [Fact]
    public void Mission_value_for_a_crafter_uses_the_supply_reward()
    {
        var value = LevelPlanner.Value(new MissionInput(Jobs.Weaver, 1, "x", 1, 4, true),
            new JobState(Jobs.Weaver, 4, 0, 0), Table);
        Assert.Equal(2000, value.RewardExp);
        Assert.Equal(2, value.LevelsNq, 3);
        Assert.Equal(4, value.LevelsHq, 3);
    }

    [Fact]
    public void Calibration_is_the_median_after_enough_samples()
    {
        var samples = new List<double>();
        foreach (var r in new[] { 1.0, 1.2, 0.9, 1.1 }) Calibration.Add(samples, r);
        Assert.Equal(1, Calibration.Factor(samples));
        Assert.False(Calibration.Add(samples, 12));
        Calibration.Add(samples, 1.3);
        Assert.Equal(1.1, Calibration.Factor(samples), 3);
    }

    [Fact]
    public void Exp_rate_counts_at_least_two_minutes()
    {
        var rate = new ExpRate(TimeSpan.FromMinutes(15));
        var t0 = DateTimeOffset.UnixEpoch;
        rate.Add(t0, 1000);
        Assert.Equal(30000, rate.PerHour(t0)!.Value, 3);
        rate.Add(t0.AddMinutes(10), 1000);
        Assert.Equal(12000, rate.PerHour(t0.AddMinutes(10))!.Value, 3);
        Assert.Null(rate.PerHour(t0.AddHours(1)));
    }
}
