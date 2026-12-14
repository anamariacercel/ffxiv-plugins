using FarmAdvisor.Core;

namespace FarmAdvisor.Core.Tests;

public class FarmRankerTests
{
    private static GatherableItem Item(uint id, GatherJob job = GatherJob.Miner, int level = 10,
        int stars = 0, bool hidden = false, bool timed = false) =>
        new(id, $"Item {id}", job, level, stars, hidden, timed, 999);

    private static MarketStats Stats(uint id, double? live, double? avg, double velocity) =>
        new(id, live, avg, velocity, null);

    private static readonly Dictionary<GatherJob, int> AllLevel50 = new()
    {
        [GatherJob.Miner] = 50, [GatherJob.Botanist] = 50, [GatherJob.Fisher] = 50,
    };

    private static IReadOnlyList<FarmRow> Rank(IEnumerable<GatherableItem> items, IEnumerable<MarketStats> stats,
        RankOptions? options = null, Dictionary<GatherJob, int>? levels = null) =>
        FarmRanker.Rank(items, levels ?? AllLevel50, stats.ToDictionary(s => s.ItemId), options ?? new RankOptions());

    [Fact]
    public void Ranks_by_gil_per_day_after_tax()
    {
        var rows = Rank(
            [Item(1), Item(2)],
            [Stats(1, live: 100, avg: 100, velocity: 10), Stats(2, live: 50, avg: 50, velocity: 100)]);

        Assert.Equal([2u, 1u], rows.Select(r => r.Item.ItemId));
        Assert.Equal(50 * 0.95 * 100, rows[0].GilPerDay, 6);
        Assert.Equal(100 * 0.95 * 10, rows[1].GilPerDay, 6);
    }

    [Fact]
    public void Caps_volume_at_max_units_per_day()
    {
        var rows = Rank([Item(1)], [Stats(1, live: 10, avg: 10, velocity: 20_000)],
            new RankOptions { MaxUnitsPerDay = 500 });

        Assert.Equal(500, rows[0].SellableUnitsPerDay);
        Assert.Equal(10 * 0.95 * 500, rows[0].GilPerDay, 6);
        Assert.Equal(20_000, rows[0].DailySaleVelocity);
    }

    [Fact]
    public void Excludes_items_above_job_level_or_for_unknown_jobs()
    {
        var levels = new Dictionary<GatherJob, int> { [GatherJob.Miner] = 20 };
        var rows = Rank(
            [Item(1, level: 20), Item(2, level: 21), Item(3, GatherJob.Botanist, level: 1)],
            [Stats(1, 10, 10, 5), Stats(2, 10, 10, 5), Stats(3, 10, 10, 5)],
            levels: levels);

        Assert.Equal([1u], rows.Select(r => r.Item.ItemId));
    }

    [Fact]
    public void Excludes_slow_sellers_and_unpriced_items()
    {
        var rows = Rank(
            [Item(1), Item(2), Item(3)],
            [Stats(1, 10, 10, velocity: 0.5), Stats(2, null, null, velocity: 5)],
            new RankOptions { MinDailyVelocity = 1 });

        Assert.Empty(rows);
    }

    [Theory]
    [InlineData(false, false, false, 1)]
    [InlineData(true, true, true, 4)]
    public void Node_type_toggles_gate_timed_hidden_and_starred(bool timed, bool hidden, bool starred, int expected)
    {
        var rows = Rank(
            [Item(1), Item(2, timed: true), Item(3, hidden: true), Item(4, stars: 2)],
            [Stats(1, 10, 10, 5), Stats(2, 10, 10, 5), Stats(3, 10, 10, 5), Stats(4, 10, 10, 5)],
            new RankOptions { IncludeTimedNodes = timed, IncludeHiddenItems = hidden, IncludeStarred = starred });

        Assert.Equal(expected, rows.Count);
    }

    [Fact]
    public void Live_listing_is_used_when_not_bait()
    {
        var p = FarmRanker.ChoosePrice(Stats(1, live: 400, avg: 100, velocity: 1), baitMultiplier: 5);
        Assert.Equal((400d, PriceSource.LiveListing), p);
    }

    [Fact]
    public void Listing_over_bait_multiple_falls_back_to_average()
    {
        var p = FarmRanker.ChoosePrice(Stats(1, live: 501, avg: 100, velocity: 1), baitMultiplier: 5);
        Assert.Equal((100d, PriceSource.AverageBaitGuard), p);
    }

    [Fact]
    public void No_listings_uses_average()
    {
        var p = FarmRanker.ChoosePrice(Stats(1, live: null, avg: 80, velocity: 1), baitMultiplier: 5);
        Assert.Equal((80d, PriceSource.AverageNoListings), p);
    }

    [Fact]
    public void Live_listing_without_history_is_trusted()
    {
        var p = FarmRanker.ChoosePrice(Stats(1, live: 300, avg: null, velocity: 1), baitMultiplier: 5);
        Assert.Equal((300d, PriceSource.LiveListing), p);
    }
}
