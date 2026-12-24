using SupplyAdvisor.Core;

namespace SupplyAdvisor.Core.Tests;

public class GarlandParserTests
{
    // Trimmed from https://www.garlandtools.org/db/doc/item/en/3/5553.json and 4850.json.
    private const string Doc = """
        {
          "item": {
            "name": "Ahriman Wing", "id": 5553,
            "vendors": [1000236, 1999999],
            "drops": [27160000002583, 1830000000242]
          },
          "partials": [
            {"type": "item", "id": "4608", "obj": {"i": 4608, "n": "Mega-Potion of Mind"}},
            {"type": "npc", "id": "1000236", "obj": {"i": 1000236, "n": "O'rhoyod", "l": 53, "t": "Tradecraft Supplier", "c": [14.42, 8.96]}},
            {"type": "npc", "id": "1017188", "obj": {"i": 1017188, "n": "Scrap Salvager", "l": 2082, "c": ["5.9", "7.3"]}},
            {"type": "mob", "id": "1830000000242", "obj": {"i": 1830000000242, "n": "Ahriman", "l": "49", "z": 46}},
            {"type": "mob", "id": "27160000002583", "obj": {"i": 27160000002583, "n": "Dirty Eye", "l": "24 - 26", "z": 125}}
          ]
        }
        """;

    [Fact]
    public void ReadsVendorsWithZoneAndCoordinates()
    {
        var sources = GarlandParser.Parse(Doc);
        var vendor = Assert.Single(sources.Vendors); // 1999999 has no partial: skipped
        Assert.Equal("O'rhoyod", vendor.Name);
        Assert.Equal("Tradecraft Supplier", vendor.Title);
        Assert.Equal(53u, vendor.PlaceNameId);
        Assert.Equal(14.42f, vendor.X!.Value, 2);
        Assert.Equal(8.96f, vendor.Y!.Value, 2);
    }

    [Fact]
    public void ReadsStringCoordinates()
    {
        var sources = GarlandParser.Parse(Doc.Replace("1999999", "1017188"));
        var salvager = sources.Vendors.Single(v => v.NpcId == 1017188);
        Assert.Equal(5.9f, salvager.X!.Value, 2);
        Assert.Equal("", salvager.Title);
    }

    [Fact]
    public void ReadsMobsInListedOrder()
    {
        var sources = GarlandParser.Parse(Doc);
        Assert.Equal(["Dirty Eye", "Ahriman"], sources.Mobs.Select(m => m.Name));
        Assert.Equal(27160000002583UL, sources.Mobs[0].MobId);
        Assert.Equal(125u, sources.Mobs[0].PlaceNameId);
        Assert.Equal(24, sources.Mobs[0].MinLevel);
        Assert.Equal(49, sources.Mobs[1].MinLevel);
    }

    [Fact]
    public void NoItemMeansNoSources()
    {
        Assert.Same(ItemSources.None, GarlandParser.Parse("""{"error": "not found"}"""));
        var empty = GarlandParser.Parse("""{"item": {"id": 1}}""");
        Assert.Empty(empty.Vendors);
        Assert.Empty(empty.Mobs);
    }

    [Fact]
    public void MobPageOfFarmableMonster()
    {
        // From https://www.garlandtools.org/db/doc/mob/en/2/1830000000242.json
        var ahriman = new MobSource(1830000000242, "Ahriman", "49", 46);
        var read = GarlandParser.WithMobPage(ahriman,
            """{"mob":{"name":"Ahriman","id":1830000000242,"coords":[24.77,21.06,22.25],"zoneid":46,"lvl":"49","drops":[5553]}}""");
        Assert.False(read.QuestOnly);
        Assert.Equal(242u, read.NameId);
    }

    [Fact]
    public void MobPageMarksQuestMonsters()
    {
        var arimaspi = new MobSource(21350000001508, "Arimaspi", "49", 46);
        var read = GarlandParser.WithMobPage(arimaspi,
            """{"mob":{"name":"Arimaspi","id":21350000001508,"quest":1,"zoneid":46,"lvl":"49","drops":[5553]}}""");
        Assert.True(read.QuestOnly);
        Assert.Equal(1508u, read.NameId);
        Assert.Same(arimaspi, GarlandParser.WithMobPage(arimaspi, """{"error":"x"}"""));
    }

    [Fact]
    public void UnreadableLevelSortsLast()
    {
        Assert.Equal(int.MaxValue, new MobSource(1, "x", "", 1).MinLevel);
        Assert.Equal(int.MaxValue, new MobSource(1, "x", "??", 1).MinLevel);
    }

    // Trimmed from https://www.garlandtools.org/db/doc/item/en/3/4898.json, with a mooch chain added.
    private const string FishDoc = """
        {
          "item": {
            "name": "Fullmoon Sardine", "id": 4898,
            "fish": {"spots": [
              {"spot": 51, "baits": [[2596]]},
              {"spot": 52, "baits": [[2596]]},
              {"spot": 101, "baits": [[2616]]},
              {"spot": 63, "baits": [[2585, 4869]]},
              {"spot": 7}
            ]}
          },
          "partials": [
            {"type": "item", "id": "2596", "obj": {"i": 2596, "n": "Spoon Worm"}},
            {"type": "item", "id": "2616", "obj": {"i": 2616, "n": "Steel Jig"}},
            {"type": "item", "id": "2585", "obj": {"i": 2585, "n": "Lugworm"}},
            {"type": "fishing", "id": "51", "obj": {"i": 51, "n": "South Bloodshore"}}
          ]
        }
        """;

    [Fact]
    public void ReadsBaitPerFishingHole()
    {
        var sources = GarlandParser.Parse(FishDoc);
        Assert.Equal(4, sources.Baits.Count);
        Assert.Equal(51u, sources.Baits[0].SpotId);
        Assert.Equal("Spoon Worm", sources.Baits[0].Bait.Name);
        Assert.Equal(2596u, sources.Baits[0].Bait.ItemId);
    }

    [Fact]
    public void ReadsMoochChainsWithUnknownNames()
    {
        var mooch = GarlandParser.Parse(FishDoc).Baits.Single(b => b.SpotId == 63);
        Assert.Equal([2585u, 4869u], mooch.Chain.Select(c => c.ItemId));
        Assert.Equal("Lugworm → Item #4869 (mooch)", mooch.Describe());
        Assert.Equal("Lugworm", mooch.Bait.Name);
    }

    [Fact]
    public void BaitForPrefersTheGivenHolesThenTheMostUsed()
    {
        var sources = GarlandParser.Parse(FishDoc);
        Assert.Equal("Steel Jig", sources.BaitFor([101u, 999u])!.Bait.Name);
        Assert.Equal("Spoon Worm", sources.BaitFor()!.Bait.Name);
        Assert.Equal("Spoon Worm", sources.BaitFor([999u])!.Bait.Name);
        Assert.Equal(["Spoon Worm", "Steel Jig", "Lugworm"], sources.DistinctBaits().Select(b => b.Bait.Name));
    }

    [Fact]
    public void NonFishHaveNoBait()
    {
        var sources = GarlandParser.Parse(Doc);
        Assert.Empty(sources.Baits);
        Assert.Null(sources.BaitFor());
    }
}
