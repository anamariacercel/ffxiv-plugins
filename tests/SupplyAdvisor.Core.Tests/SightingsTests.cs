using SupplyAdvisor.Core;

namespace SupplyAdvisor.Core.Tests;

public class SightingsTests
{
    private const uint EasternLaNoscea = 32;
    private const uint EasternLaNosceaMap = 17;

    // Grass raptor (BNpcName 411) in Teamcraft's monsters.json: three camps,
    // north-east near Wineport, west, and south. Garland's single "coords"
    // for it, (20.2, 26.9), is their average and lands where none are.
    private static readonly (float X, float Y)[] GrassRaptor =
    [
        (23.1f, 21.3f), (16.7f, 25.6f), (23.1f, 21.4f), (24.2f, 19.9f), (16.5f, 25.6f), (23.7f, 19.6f), (24.4f, 20.1f),
        (15.3f, 26.4f), (15.9f, 26f), (18.1f, 34.1f), (19.7f, 35.1f), (16.7f, 25.6f), (23.1f, 21.5f), (23.9f, 20.9f),
        (18.2f, 35.1f), (15.9f, 26f), (24f, 21.8f), (23.2f, 20.2f), (15.9f, 25.8f), (18.2f, 35.2f), (19.6f, 34.2f),
        (15.9f, 25.8f), (23.2f, 20.3f), (19.5f, 35.3f), (16.8f, 26.1f), (18f, 34.2f), (23.1f, 21.3f), (19.2f, 34.9f),
        (16.8f, 26.2f), (15.8f, 25.9f), (17f, 26f),
    ];

    private static List<Sighting> Raptors() =>
        GrassRaptor.Select(p => new Sighting(EasternLaNoscea, EasternLaNosceaMap, p.X, p.Y, false)).ToList();

    [Fact]
    public void PicksARealSightingInTheBiggestCamp()
    {
        var camp = SpawnAreas.Best(Raptors(), EasternLaNoscea, EasternLaNosceaMap)!;
        Assert.Equal(3, camp.Groups);
        Assert.Equal(12, camp.Count); // the west camp, around (16, 26); north-east has 11, south 8
        Assert.Contains((camp.X, camp.Y), GrassRaptor);
        Assert.InRange(camp.X, 15f, 17.5f);
        Assert.InRange(camp.Y, 25f, 27f);
    }

    [Fact]
    public void NeverTheAverageOfSeparateCamps()
    {
        var camp = SpawnAreas.Best(Raptors(), EasternLaNoscea, EasternLaNosceaMap)!;
        var distanceToAverage = MathF.Sqrt((camp.X - 20.2f) * (camp.X - 20.2f) + (camp.Y - 26.9f) * (camp.Y - 26.9f));
        Assert.True(distanceToAverage > 3f);
    }

    [Fact]
    public void IgnoresOtherZonesAndFates()
    {
        var sightings = Raptors();
        sightings.Add(new Sighting(99, 5, 10f, 10f, false));
        for (var i = 0; i < 20; i++) sightings.Add(new Sighting(EasternLaNoscea, EasternLaNosceaMap, 30f, 30f, true));
        var camp = SpawnAreas.Best(sightings, EasternLaNoscea, EasternLaNosceaMap)!;
        Assert.Equal(3, camp.Groups);
        Assert.Null(SpawnAreas.Best(sightings, 1234, 1));
        Assert.Null(SpawnAreas.Best([new Sighting(7, 1, 5f, 5f, true)], 7, 1));
    }

    [Fact]
    public void FallsBackToTheZonesOtherMap()
    {
        var camp = SpawnAreas.Best([new Sighting(7, 41, 12f, 8f, false)], 7, 40)!;
        Assert.Equal(41u, camp.MapId);
        Assert.Equal(1, camp.Count);
    }

    [Fact]
    public void ParsesTeamcraftMonsters()
    {
        const string json = """
            {
              "411": {"baseid": 2, "positions": [
                {"map": 17, "zoneid": 32, "level": 32, "hp": 1000, "fate": 0, "x": 23.1, "y": 21.3, "z": 0},
                {"map": 17, "zoneid": 32, "level": 32, "hp": 1000, "fate": 512, "x": 16.7, "y": 25.6, "z": 0},
                {"map": 17, "zoneid": 32, "x": 1}
              ]},
              "0": {"baseid": 952, "positions": [{"map": 858, "zoneid": 4506, "fate": 0, "x": 17.4, "y": 11.3}]},
              "500": {"baseid": 3, "positions": []}
            }
            """;
        var parsed = SightingsParser.Parse(json);
        var raptor = Assert.Single(parsed).Value;
        Assert.Equal(2, raptor.Count);
        Assert.Equal(new Sighting(32, 17, 23.1f, 21.3f, false), raptor[0]);
        Assert.True(raptor[1].Fate);
    }
}
