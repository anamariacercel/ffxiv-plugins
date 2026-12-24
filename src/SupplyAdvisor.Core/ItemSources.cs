using System.Globalization;
using System.Text.Json;

namespace SupplyAdvisor.Core;

/// <summary>An NPC that sells an item for gil.</summary>
/// <param name="PlaceNameId">The PlaceName row of the zone the NPC stands in.</param>
/// <param name="X">Map coordinate, as the in-game map shows it; null when unknown.</param>
public sealed record VendorSource(uint NpcId, string Name, string Title, uint PlaceNameId, float? X, float? Y);

/// <summary>A monster that drops an item.</summary>
/// <param name="MobId">Garland's id: BNpcBase row × 10^10 + BNpcName row.</param>
/// <param name="Level">As Garland Tools gives it: a number or a range such as "24 - 26".</param>
/// <param name="PlaceNameId">The PlaceName row of the zone the monster lives in.</param>
public sealed record MobSource(ulong MobId, string Name, string Level, uint PlaceNameId)
{
    /// <summary>Only spawns for a quest: you can't farm it.</summary>
    public bool QuestOnly { get; init; }

    /// <summary>The BNpcName row: the name the Hunting Log and Teamcraft know the monster by.</summary>
    public uint NameId => (uint)(MobId % 10_000_000_000UL);

    /// <summary>The lowest level in <see cref="Level"/>, for sorting; int.MaxValue when unreadable.</summary>
    public int MinLevel
    {
        get
        {
            var first = Level.Split('-', StringSplitOptions.TrimEntries)[0];
            return int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : int.MaxValue;
        }
    }
}

/// <summary>A bait you can buy, or a fish to mooch with.</summary>
public sealed record BaitStep(uint ItemId, string Name);

/// <summary>
/// What to fish a catch with at one fishing hole: the bait, then any fish to
/// mooch with in order (Lugworm → Merlthor Goby → the catch).
/// </summary>
/// <param name="SpotId">The FishingSpot row.</param>
public sealed record FishBait(uint SpotId, IReadOnlyList<BaitStep> Chain)
{
    /// <summary>The bait itself: what you buy.</summary>
    public BaitStep Bait => Chain[0];

    /// <summary>"Lugworm", or "Lugworm → Merlthor Goby (mooch)".</summary>
    public string Describe() => Chain.Count == 1
        ? Chain[0].Name
        : string.Join(" → ", Chain.Select(c => c.Name)) + " (mooch)";

    /// <summary>The same chain of items, whatever the spot.</summary>
    public string Key => string.Join(",", Chain.Select(c => c.ItemId));
}

/// <summary>Where to buy an item or which monsters drop it, and for fish, the bait.</summary>
public sealed record ItemSources(IReadOnlyList<VendorSource> Vendors, IReadOnlyList<MobSource> Mobs)
{
    public static readonly ItemSources None = new([], []);

    /// <summary>For fish: the bait per fishing hole. Empty for anything else.</summary>
    public IReadOnlyList<FishBait> Baits { get; init; } = [];

    /// <summary>
    /// The bait to use: the one for a hole in <paramref name="spotIds"/> when
    /// any is given and listed, else the one most holes use. Null for no bait known.
    /// </summary>
    public FishBait? BaitFor(IReadOnlyCollection<uint>? spotIds = null)
    {
        if (Baits.Count == 0) return null;
        var pool = spotIds is { Count: > 0 } ? Baits.Where(b => spotIds.Contains(b.SpotId)).ToList() : [];
        if (pool.Count == 0) pool = Baits.ToList();
        return pool.GroupBy(b => b.Key).OrderByDescending(g => g.Count()).First().First();
    }

    /// <summary>Every different bait chain, most-used first.</summary>
    public IReadOnlyList<FishBait> DistinctBaits() =>
        Baits.GroupBy(b => b.Key).OrderByDescending(g => g.Count()).Select(g => g.First()).ToList();
}

/// <summary>
/// Reads Garland Tools' item document (GET /db/doc/item/en/3/{id}.json). The
/// game's own sheets have no drop tables, and only partly place shop NPCs, so
/// vendors and monsters both come from there. The item lists the NPC and
/// monster ids; their names and zones are in the document's "partials".
/// </summary>
public static class GarlandParser
{
    /// <summary>
    /// Adds what a monster's own page (GET /db/doc/mob/en/2/{id}.json) says
    /// to a monster from an item's page: whether it only spawns for a quest.
    /// The page's "coords" are not used: they average every spawn point, so
    /// for a monster with several camps they fall between them, where none are.
    /// </summary>
    public static MobSource WithMobPage(MobSource mob, string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("mob", out var m)) return mob;
        return mob with { QuestOnly = Number(m, "quest") is > 0 };
    }

    public static ItemSources Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("item", out var item)) return ItemSources.None;

        var vendorIds = Ids(item, "vendors");
        var mobIds = Ids(item, "drops");
        var npcs = new Dictionary<ulong, JsonElement>();
        var mobs = new Dictionary<ulong, JsonElement>();
        var items = new Dictionary<ulong, string>();
        if (root.TryGetProperty("partials", out var partials) && partials.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in partials.EnumerateArray())
            {
                if (!p.TryGetProperty("obj", out var obj) || !p.TryGetProperty("type", out var type)) continue;
                if (Number(obj, "i") is not { } id) continue;
                switch (type.GetString())
                {
                    case "npc": npcs[(ulong)id] = obj; break;
                    case "mob": mobs[(ulong)id] = obj; break;
                    case "item": items[(ulong)id] = Text(obj, "n"); break;
                }
            }
        }

        var vendors = new List<VendorSource>();
        foreach (var id in vendorIds)
        {
            if (!npcs.TryGetValue(id, out var npc)) continue;
            float? x = null, y = null;
            if (npc.TryGetProperty("c", out var c) && c.ValueKind == JsonValueKind.Array && c.GetArrayLength() >= 2)
            {
                x = (float?)Number(c[0]);
                y = (float?)Number(c[1]);
            }
            vendors.Add(new VendorSource(
                (uint)id,
                Text(npc, "n"),
                Text(npc, "t"),
                (uint)(Number(npc, "l") ?? 0),
                x,
                y));
        }

        var drops = new List<MobSource>();
        foreach (var id in mobIds)
        {
            if (!mobs.TryGetValue(id, out var mob)) continue;
            drops.Add(new MobSource(id, Text(mob, "n"), Text(mob, "l"), (uint)(Number(mob, "z") ?? 0)));
        }

        return new ItemSources(vendors, drops) { Baits = Baits(item, items) };
    }

    /// <summary>
    /// item.fish.spots[]: each fishing hole's "baits", a list of chains of
    /// item ids, the bait first and then the fish to mooch with. Spearfishing
    /// holes have none.
    /// </summary>
    private static List<FishBait> Baits(JsonElement item, Dictionary<ulong, string> names)
    {
        var result = new List<FishBait>();
        if (!item.TryGetProperty("fish", out var fish) || fish.ValueKind != JsonValueKind.Object ||
            !fish.TryGetProperty("spots", out var spots) || spots.ValueKind != JsonValueKind.Array)
            return result;
        foreach (var spot in spots.EnumerateArray())
        {
            if (spot.ValueKind != JsonValueKind.Object || Number(spot, "spot") is not { } spotId) continue;
            if (!spot.TryGetProperty("baits", out var chains) || chains.ValueKind != JsonValueKind.Array) continue;
            foreach (var chain in chains.EnumerateArray())
            {
                if (chain.ValueKind != JsonValueKind.Array) continue;
                var steps = new List<BaitStep>();
                foreach (var e in chain.EnumerateArray())
                {
                    if (Number(e) is not { } id || id <= 0) continue;
                    steps.Add(new BaitStep((uint)id, names.GetValueOrDefault((ulong)id) is { Length: > 0 } n ? n : $"Item #{(uint)id}"));
                }
                if (steps.Count > 0) result.Add(new FishBait((uint)spotId, steps));
            }
        }
        return result;
    }

    private static List<ulong> Ids(JsonElement item, string name)
    {
        var ids = new List<ulong>();
        if (!item.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return ids;
        foreach (var e in list.EnumerateArray())
        {
            if (Number(e) is { } d && d >= 0) ids.Add((ulong)d);
        }
        return ids;
    }

    private static string Text(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()
            : "";

    private static double? Number(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) ? Number(v) : null;

    /// <summary>Garland mixes numbers and numeric strings ("5.9"): read either.</summary>
    private static double? Number(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Number => v.GetDouble(),
        JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
        _ => null,
    };
}
