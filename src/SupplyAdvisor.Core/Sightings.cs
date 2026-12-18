using System.Text.Json;

namespace SupplyAdvisor.Core;

/// <summary>One place a monster was seen, as players reported it to Teamcraft.</summary>
/// <param name="PlaceNameId">The zone's PlaceName row.</param>
/// <param name="MapId">The Map row the coordinates are on.</param>
/// <param name="X">Map coordinates, as the in-game map shows them.</param>
/// <param name="Fate">Seen as part of a FATE: not a regular spawn.</param>
public readonly record struct Sighting(uint PlaceNameId, uint MapId, float X, float Y, bool Fate);

/// <summary>A group of sightings close together: one camp of a monster.</summary>
/// <param name="X">A real sighting at the middle of the group, so the flag always lands where one was seen.</param>
/// <param name="Count">Sightings in the group: more means more spawns there.</param>
/// <param name="Groups">How many separate groups the monster has in that zone.</param>
public sealed record SpawnArea(uint MapId, float X, float Y, int Count, int Groups);

/// <summary>
/// Reads Teamcraft's monsters.json (libs/data/src/lib/json/monsters.json in
/// the ffxiv-teamcraft repository): BNpcName row → base id and every
/// reported position, with zone (PlaceName) and map.
/// </summary>
public static class SightingsParser
{
    public static Dictionary<uint, List<Sighting>> Parse(Stream json)
    {
        using var doc = JsonDocument.Parse(json);
        return Parse(doc);
    }

    public static Dictionary<uint, List<Sighting>> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return Parse(doc);
    }

    private static Dictionary<uint, List<Sighting>> Parse(JsonDocument doc)
    {
        var result = new Dictionary<uint, List<Sighting>>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return result;
        foreach (var monster in doc.RootElement.EnumerateObject())
        {
            if (!uint.TryParse(monster.Name, out var nameId) || nameId == 0) continue;
            if (!monster.Value.TryGetProperty("positions", out var positions) || positions.ValueKind != JsonValueKind.Array) continue;
            var list = new List<Sighting>(positions.GetArrayLength());
            foreach (var p in positions.EnumerateArray())
            {
                if (!TryUInt(p, "zoneid", out var zone) || !TryUInt(p, "map", out var map)) continue;
                if (!TryFloat(p, "x", out var x) || !TryFloat(p, "y", out var y)) continue;
                var fate = TryUInt(p, "fate", out var f) && f != 0;
                list.Add(new Sighting(zone, map, x, y, fate));
            }
            if (list.Count > 0) result[nameId] = list;
        }
        return result;
    }

    private static bool TryUInt(JsonElement e, string name, out uint value)
    {
        value = 0;
        return e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetUInt32(out value);
    }

    private static bool TryFloat(JsonElement e, string name, out float value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Number) return false;
        value = (float)v.GetDouble();
        return true;
    }
}

public static class SpawnAreas
{
    /// <summary>Sightings closer than this (map units) belong to the same group.</summary>
    public const float GroupRadius = 3f;

    /// <summary>
    /// Where to look for a monster in a zone: the biggest group of its
    /// sightings there, outside FATEs. Groups are found by chaining
    /// sightings within <see cref="GroupRadius"/> of each other; the spot is
    /// the group's sighting nearest the group's average, a place it really
    /// was. Sightings on <paramref name="preferredMap"/> are used when there
    /// are any. Null when it was never seen in that zone.
    /// </summary>
    public static SpawnArea? Best(IEnumerable<Sighting> sightings, uint placeNameId, uint preferredMap)
    {
        var inZone = sightings.Where(s => s.PlaceNameId == placeNameId && !s.Fate).ToList();
        if (inZone.Count == 0) return null;
        var onMap = inZone.Where(s => s.MapId == preferredMap).ToList();
        var points = onMap.Count > 0
            ? onMap
            : inZone.GroupBy(s => s.MapId).OrderByDescending(g => g.Count()).First().ToList();

        var groups = Group(points);
        var biggest = groups.OrderByDescending(g => g.Count).First();
        var mx = biggest.Average(s => s.X);
        var my = biggest.Average(s => s.Y);
        var spot = biggest.OrderBy(s => (s.X - mx) * (s.X - mx) + (s.Y - my) * (s.Y - my)).First();
        return new SpawnArea(spot.MapId, spot.X, spot.Y, biggest.Count, groups.Count);
    }

    private static List<List<Sighting>> Group(List<Sighting> points)
    {
        const float r2 = GroupRadius * GroupRadius;
        var groups = new List<List<Sighting>>();
        var seen = new bool[points.Count];
        for (var i = 0; i < points.Count; i++)
        {
            if (seen[i]) continue;
            var group = new List<Sighting>();
            var queue = new Queue<int>();
            queue.Enqueue(i);
            seen[i] = true;
            while (queue.Count > 0)
            {
                var a = points[queue.Dequeue()];
                group.Add(a);
                for (var j = 0; j < points.Count; j++)
                {
                    if (seen[j]) continue;
                    var b = points[j];
                    if ((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) > r2) continue;
                    seen[j] = true;
                    queue.Enqueue(j);
                }
            }
            groups.Add(group);
        }
        return groups;
    }
}
