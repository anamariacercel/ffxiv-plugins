using SupplyAdvisor.Core;

namespace SupplyAdvisor.Core.Tests;

public class SupplyDutiesTests
{
    private static readonly Dictionary<uint, string> Names = new()
    {
        [1] = "Maple Clogs",
        [2] = "Maple Shortbow",
        [3] = "Hart Guisarme",
        [4] = "Cedar Longbow",
        [10] = "Copper Ore",
    };

    private static SupplyDuties Duties() => new(
    [
        new SupplyDutyCell(1, Jobs.Carpenter, [(1, 1)]),
        new SupplyDutyCell(2, Jobs.Carpenter, [(2, 1)]),
        new SupplyDutyCell(50, Jobs.Carpenter, [(3, 1), (4, 1)]),
        new SupplyDutyCell(1, Jobs.Miner, [(10, 10)]),
        new SupplyDutyCell(3, Jobs.Miner, []),
    ]);

    [Fact]
    public void Falls_back_to_the_nearest_lower_level_with_items()
    {
        Assert.Equal(1, Duties().CandidatesFor(Jobs.Miner, 4)!.Level);
        Assert.Equal(2, Duties().CandidatesFor(Jobs.Carpenter, 49)!.Level);
        Assert.Null(Duties().CandidatesFor(Jobs.Weaver, 50));
    }

    [Fact]
    public void Level_of_a_mission_item_is_its_highest_cell_at_or_below_the_level()
    {
        Assert.Equal(50, Duties().LevelOf(Jobs.Carpenter, 3, 60));
        Assert.Null(Duties().LevelOf(Jobs.Carpenter, 3, 49));
        Assert.Equal(1, Duties().LevelOf(Jobs.Miner, 10, 30));
        Assert.Null(Duties().LevelOf(Jobs.Botanist, 10, 30));
    }

    [Fact]
    public void Finds_the_days_items_in_window_text()
    {
        var texts = new[] { "Supply Mission", "Hart Guisarme", "Lv. 50", " Copper Ore ", "x10" };
        var levels = new Dictionary<uint, int> { [Jobs.Carpenter] = 50, [Jobs.Miner] = 1 };

        var missions = Duties().MatchInText(texts, levels, id => Names.GetValueOrDefault(id));

        Assert.Contains(new Mission(Jobs.Carpenter, 3, 1), missions);
        Assert.Contains(new Mission(Jobs.Miner, 10, 10), missions);
    }

    [Fact]
    public void Takes_the_highest_level_match_when_a_job_matches_twice()
    {
        var texts = new[] { "Maple Shortbow", "Hart Guisarme" };
        var levels = new Dictionary<uint, int> { [Jobs.Carpenter] = 50 };

        Assert.Equal([new Mission(Jobs.Carpenter, 3, 1)], Duties().MatchInText(texts, levels, id => Names.GetValueOrDefault(id)));
    }

    [Fact]
    public void Finds_items_from_below_your_exact_level()
    {
        // Seen in game: a Carpenter above 45 was offered a level-45 item.
        var texts = new[] { "Maple Shortbow" };
        var levels = new Dictionary<uint, int> { [Jobs.Carpenter] = 47 };

        Assert.Equal([new Mission(Jobs.Carpenter, 2, 1)], Duties().MatchInText(texts, levels, id => Names.GetValueOrDefault(id)));
    }

    [Fact]
    public void Ignores_items_above_your_level()
    {
        var texts = new[] { "Hart Guisarme" };
        var levels = new Dictionary<uint, int> { [Jobs.Carpenter] = 30 };

        Assert.Empty(Duties().MatchInText(texts, levels, id => Names.GetValueOrDefault(id)));
    }

    [Fact]
    public void Reads_names_wrapped_in_leftover_codes()
    {
        // Raw Timers strings look like this when the colour codes aren't stripped.
        var texts = new[] { "H%I&Hart GuisarmeIH", "0/0" };
        var levels = new Dictionary<uint, int> { [Jobs.Carpenter] = 50 };

        Assert.Equal([new Mission(Jobs.Carpenter, 3, 1)], Duties().MatchInText(texts, levels, id => Names.GetValueOrDefault(id)));
    }

    [Fact]
    public void Prefers_the_longest_name_a_text_contains()
    {
        var names = new Dictionary<uint, string> { [1] = "Linen Coatee", [2] = "Linen Coatee of Crafting" };
        var duties = new SupplyDuties(
        [
            new SupplyDutyCell(30, Jobs.Leatherworker, [(1, 1)]),
            new SupplyDutyCell(38, Jobs.Weaver, [(2, 1)]),
        ]);
        var levels = new Dictionary<uint, int> { [Jobs.Leatherworker] = 45, [Jobs.Weaver] = 40 };

        var missions = duties.MatchInText(["xLinen Coatee of Craftingx"], levels, id => names.GetValueOrDefault(id));

        Assert.Equal([new Mission(Jobs.Weaver, 2, 1)], missions);
    }

    [Fact]
    public void Looks_up_the_job_of_an_item()
    {
        Assert.Equal((Jobs.Miner, 10), Duties().Lookup(10));
        Assert.Null(Duties().Lookup(99));
    }

    [Theory]
    [InlineData("2026-12-18T19:59:00Z", "2026-12-17T20:00:00Z")]
    [InlineData("2026-12-18T20:00:00Z", "2026-12-18T20:00:00Z")]
    [InlineData("2026-12-18T23:30:00+02:00", "2026-12-18T20:00:00Z")]
    public void Mission_day_starts_at_20_utc(string now, string start)
    {
        Assert.Equal(DateTimeOffset.Parse(start), MissionDay.Start(DateTimeOffset.Parse(now)));
    }
}
