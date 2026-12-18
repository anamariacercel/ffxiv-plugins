using FarmAdvisor.Core;

namespace FarmAdvisor.Core.Tests;

public class CatalogTests
{
    [Fact]
    public void Merges_occurrences_per_item_and_job()
    {
        var merged = Catalog.Merge(
        [
            new(1, "Ore", GatherJob.Miner, 30, 1, IsHidden: true, IsTimedNode: true, 999),
            new(1, "Ore", GatherJob.Miner, 25, 0, IsHidden: false, IsTimedNode: true, 999),
            new(1, "Ore", GatherJob.Botanist, 40, 0, IsHidden: false, IsTimedNode: false, 999),
        ]);

        Assert.Equal(2, merged.Count);
        var miner = merged.Single(m => m.Job == GatherJob.Miner);
        Assert.Equal(25, miner.Level);
        Assert.Equal(0, miner.Stars);
        Assert.False(miner.IsHidden);   // one visible occurrence is enough
        Assert.True(miner.IsTimedNode); // every occurrence is timed
    }
}

public class AggregatedParserTests
{
    // Trimmed from a real /api/v2/aggregated/Phoenix/5114,5106 response.
    private const string Sample = """
    {"results":[
      {"itemId":5114,
       "nq":{"minListing":{"world":{"price":101},"dc":{"price":101,"worldId":56}},
             "averageSalePrice":{"world":{"price":290.52}},
             "dailySaleVelocity":{"world":{"quantity":1106.84}}},
       "hq":{"minListing":{},"averageSalePrice":{},"dailySaleVelocity":{}},
       "worldUploadTimes":[{"worldId":56,"timestamp":1797208465047}]},
      {"itemId":5106,
       "nq":{"minListing":{"dc":{"price":58,"worldId":36}},
             "averageSalePrice":{},
             "dailySaleVelocity":{}},
       "hq":{},
       "worldUploadTimes":[{"worldId":56,"timestamp":1797241272462},{"worldId":36,"timestamp":1797205356057}]}
    ],"failedItems":[]}
    """;

    [Fact]
    public void Reads_world_level_nq_figures()
    {
        var stats = AggregatedParser.Parse(Sample, worldId: 56);

        var a = stats[5114];
        Assert.Equal(101, a.MinListing);
        Assert.Equal(290.52, a.AverageSalePrice);
        Assert.Equal(1106.84, a.DailySaleVelocity);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797208465047), a.LastUpload);
    }

    [Fact]
    public void Reads_hq_figures_alongside_nq()
    {
        const string json = """
        {"results":[{"itemId":3000,
          "nq":{"minListing":{"world":{"price":900}},"averageSalePrice":{"world":{"price":1000}},"dailySaleVelocity":{"world":{"quantity":2}}},
          "hq":{"minListing":{"world":{"price":4500}},"averageSalePrice":{"world":{"price":5000}},"dailySaleVelocity":{"world":{"quantity":0.5}}},
          "worldUploadTimes":[]}]}
        """;

        var t = AggregatedParser.ParseTiers(json)[3000];

        Assert.Equal(900, t.Nq.MinListing);
        Assert.Equal(4500, t.Hq.MinListing);
        Assert.Equal(5000, t.Hq.AverageSalePrice);
        Assert.Equal(0.5, t.Hq.DailySaleVelocity);
        Assert.Equal(t.Nq, AggregatedParser.Parse(json)[3000]);
    }

    [Fact]
    public void Missing_world_figures_become_null_or_zero()
    {
        var b = AggregatedParser.Parse(Sample, worldId: 56)[5106];

        Assert.Null(b.MinListing); // only a DC listing exists, not one on the world
        Assert.Null(b.AverageSalePrice);
        Assert.Equal(0, b.DailySaleVelocity);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797241272462), b.LastUpload);
    }

    [Fact]
    public void Without_world_id_uses_newest_upload()
    {
        var b = AggregatedParser.Parse(Sample)[5106];
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1797241272462), b.LastUpload);
    }

    [Fact]
    public void Tolerates_empty_or_unexpected_payloads()
    {
        Assert.Empty(AggregatedParser.Parse("{}"));
        Assert.Empty(AggregatedParser.Parse("""{"results":null}"""));
    }
}
