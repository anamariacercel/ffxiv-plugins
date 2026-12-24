using LevelAdvisor.Core;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

/// <summary>
/// The EXP tables, gathering spots with their map positions, aetherytes and
/// the supply mission table, read once from the game's own sheets (Lumina)
/// so they match the installed patch.
/// </summary>
internal sealed class LevelData
{
    /// <summary>GatheringPoint.Type of regular (untimed) nodes.</summary>
    private const byte RegularNode = 1;

    /// <summary>Zones with nodes but no aetheryte, and the zone you reach them from.</summary>
    private static readonly Dictionary<uint, uint> ReachedFrom = new()
    {
        [399] = 478, // The Dravanian Hinterlands, from Idyllshire
    };

    /// <summary>Each Grand Company's city aetheryte, and where its Personnel Officer is.</summary>
    private static readonly Dictionary<uint, (uint Aetheryte, string Where)> GrandCompanies = new()
    {
        [1] = (8, "the Maelstrom's Personnel Officer, Limsa Lominsa Upper Decks (aethernet: The Aftcastle)"),
        [2] = (2, "the Order of the Twin Adder's Personnel Officer, New Gridania"),
        [3] = (9, "the Immortal Flames' Personnel Officer, Hall of Flames, Ul'dah"),
    };

    private readonly ExcelModule data;
    private readonly Dictionary<uint, List<uint>> aetherytesByTerritory;
    private readonly Dictionary<uint, (float X, float Y)> aetherytePositions;
    private readonly Dictionary<uint, int> gatherLevels = [];

    public LevelData(ExcelModule data)
    {
        this.data = data;
        Exp = BuildExpTable(data);
        Nodes = [.. BuildNodes(data), .. BuildFishingHoles(data)];
        foreach (var node in Nodes)
            foreach (var item in node.Items)
                gatherLevels.TryAdd(item.ItemId, item.Level);
        aetherytesByTerritory = data.GetSheet<Aetheryte>()
            .Where(a => a.IsAetheryte && a.Territory.RowId != 0)
            .GroupBy(a => a.Territory.RowId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.RowId).ToList());
        AddCityShards(data, aetherytesByTerritory);
        aetherytePositions = BuildAetherytePositions(data);
        Duties = BuildDuties(data);
    }

    public ExpTable Exp { get; }

    /// <summary>Regular mining and botany nodes, and fishing holes, in open-world zones.</summary>
    public IReadOnlyList<Node> Nodes { get; }

    public SupplyDuties Duties { get; }

    public string? ItemName(uint itemId) =>
        data.GetSheet<Item>().TryGetRow(itemId, out var item) ? item.Name.ExtractText() : null;

    /// <summary>The level needed to equip an item; 0 when unknown.</summary>
    public int EquipLevel(uint itemId) =>
        data.GetSheet<Item>().TryGetRow(itemId, out var item) ? item.LevelEquip : 0;

    /// <summary>The gathering level of an item on regular nodes or in fishing holes; null when none.</summary>
    public int? GatherLevel(uint itemId) => gatherLevels.TryGetValue(itemId, out var l) ? l : null;

    public string JobName(uint jobId) =>
        data.GetSheet<ClassJob>().TryGetRow(jobId, out var job) ? Capitalize(job.Name.ExtractText()) : Jobs.Abbrev(jobId);

    public string GrandCompanyName(uint gc) =>
        gc != 0 && data.GetSheet<GrandCompany>().TryGetRow(gc, out var row) ? row.Name.ExtractText() : "";

    /// <summary>The city aetheryte for your Grand Company and where to turn in there.</summary>
    public (uint Aetheryte, string Where)? TurnIn(uint grandCompany) =>
        GrandCompanies.TryGetValue(grandCompany, out var gc) ? gc : null;

    /// <summary>Whether an aetheryte for the zone is attuned. Zones with none to check count as open.</summary>
    public bool CanReach(uint territoryId, Func<uint, bool> isAetheryteUnlocked)
    {
        var via = ReachedFrom.GetValueOrDefault(territoryId, territoryId);
        return !aetherytesByTerritory.TryGetValue(via, out var aetherytes) || aetherytes.Any(isAetheryteUnlocked);
    }

    /// <summary>
    /// Attuned aetherytes for a spot, nearest first when its map coordinates
    /// are known. Empty when none is attuned or the zone has none.
    /// </summary>
    public List<uint> AetherytesFor(uint territoryId, float? x, float? y, Func<uint, bool> isAetheryteUnlocked)
    {
        var via = ReachedFrom.GetValueOrDefault(territoryId, territoryId);
        if (!aetherytesByTerritory.TryGetValue(via, out var aetherytes)) return [];
        var open = aetherytes.Where(isAetheryteUnlocked).ToList();
        if (via != territoryId || x is not { } px || y is not { } py) return open;
        return open
            .OrderBy(a => aetherytePositions.TryGetValue(a, out var p)
                ? (p.X - px) * (p.X - px) + (p.Y - py) * (p.Y - py)
                : float.MaxValue)
            .ToList();
    }

    public string AetheryteName(uint aetheryteId) =>
        data.GetSheet<Aetheryte>().TryGetRow(aetheryteId, out var a)
            ? a.PlaceName.ValueNullable?.Name.ExtractText() ?? $"Aetheryte #{aetheryteId}"
            : $"Aetheryte #{aetheryteId}";

    public uint MapOf(uint territoryId) =>
        data.GetSheet<TerritoryType>().TryGetRow(territoryId, out var t) ? t.Map.RowId : 0;

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static ExpTable BuildExpTable(ExcelModule data)
    {
        var gather = data.GetSheet<GatheringExp>().OrderBy(r => r.RowId).Select(r => r.Exp).ToList();
        // The cap is the highest item level with EXP: it follows the game's expansions.
        var maxLevel = gather.FindLastIndex(e => e > 0);
        var toNext = data.GetSheet<ParamGrow>().OrderBy(r => r.RowId).Select(r => (long)r.ExpToNext).ToList();
        var rewards = data.GetSheet<GCSupplyDutyReward>().OrderBy(r => r.RowId)
            .Select(r => ((long)r.ExperienceSupply, (long)r.ExperienceProvisioning)).ToList();
        return new ExpTable(toNext, gather, rewards, Math.Max(1, maxLevel));
    }

    // GatheringType rows: 0 Mining, 1 Quarrying, 2 Logging, 3 Harvesting.
    private static uint? JobFor(uint gatheringType) => gatheringType switch
    {
        0 or 1 => Jobs.Miner,
        2 or 3 => Jobs.Botanist,
        _ => null,
    };

    /// <summary>
    /// Regular mining and botany nodes, one per GatheringPointBase and zone:
    /// the points sharing a base stand together and give the same items.
    /// </summary>
    private static IEnumerable<Node> BuildNodes(ExcelModule data)
    {
        var territories = data.GetSheet<TerritoryType>();
        var gatheringItems = data.GetSheet<GatheringItem>();
        var exported = data.GetSheet<ExportedGatheringPoint>();
        var items = data.GetSheet<Item>();
        var seen = new HashSet<(uint, uint)>();

        foreach (var point in data.GetSheet<GatheringPoint>())
        {
            if (point.Type != RegularNode) continue;
            var territoryId = point.TerritoryType.RowId;
            if (!territories.TryGetRow(territoryId, out var territory) || territory.PlaceName.RowId == 0) continue;
            // Instanced zones (the Diadem) can't be visited for a quick gather.
            if (territory.ContentFinderCondition.RowId != 0) continue;
            if (point.GatheringPointBase.ValueNullable is not { } pointBase) continue;
            if (JobFor(pointBase.GatheringType.RowId) is not { } job) continue;
            if (!seen.Add((pointBase.RowId, territoryId))) continue;

            var nodeItems = new List<NodeItem>();
            foreach (var slot in pointBase.Item)
            {
                if (slot.RowId == 0 || !gatheringItems.TryGetRow(slot.RowId, out var gi)) continue;
                if (gi.IsHidden || gi.GatheringItemLevel.ValueNullable is not { } lvl || lvl.Stars > 0) continue;
                if (!items.TryGetRow(gi.Item.RowId, out var item) || !IsRegular(item)) continue;
                var name = item.Name.ExtractText();
                if (name.Length == 0) continue;
                nodeItems.Add(new NodeItem(item.RowId, name, lvl.GatheringItemLevel));
            }
            if (nodeItems.Count == 0) continue;

            float? x = null, y = null;
            if (exported.TryGetRow(pointBase.RowId, out var spot) && territory.Map.ValueNullable is { SizeFactor: > 0 } map)
            {
                x = WorldToMap(spot.X, map.OffsetX, map.SizeFactor);
                y = WorldToMap(spot.Y, map.OffsetY, map.SizeFactor);
            }

            yield return new Node(
                pointBase.RowId,
                job,
                territoryId,
                territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                point.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                pointBase.GatheringLevel,
                nodeItems,
                Math.Max(1, (int)point.Count),
                x,
                y,
                false);
        }
    }

    /// <summary>Fishing holes in open-world zones, with the fish any angler can catch there.</summary>
    private static IEnumerable<Node> BuildFishingHoles(ExcelModule data)
    {
        var territories = data.GetSheet<TerritoryType>();
        var items = data.GetSheet<Item>();
        var fish = new Dictionary<uint, FishParameter>();
        foreach (var f in data.GetSheet<FishParameter>())
        {
            // Big fish and ocean fishing catches aren't what you level on.
            if (f.IsInLog && !f.IsHidden && f.OceanStars == 0 && f.Item.RowId != 0) fish.TryAdd(f.Item.RowId, f);
        }

        foreach (var spot in data.GetSheet<FishingSpot>())
        {
            if (spot.Rare) continue;
            var territoryId = spot.TerritoryType.RowId;
            if (!territories.TryGetRow(territoryId, out var territory) || territory.PlaceName.RowId == 0) continue;
            if (territory.ContentFinderCondition.RowId != 0) continue;

            var catches = new List<NodeItem>();
            foreach (var ref_ in spot.Item)
            {
                if (!fish.TryGetValue(ref_.RowId, out var f) || f.GatheringItemLevel.ValueNullable is not { } lvl) continue;
                if (!items.TryGetRow(ref_.RowId, out var item) || !IsRegular(item)) continue;
                catches.Add(new NodeItem(item.RowId, item.Name.ExtractText(), lvl.GatheringItemLevel));
            }
            if (catches.Count == 0) continue;

            float? x = null, y = null;
            if (territory.Map.ValueNullable is { SizeFactor: > 0 } map)
            {
                // Fishing holes are placed in the 2048-pixel map texture, like map markers.
                var scale = map.SizeFactor / 100f;
                x = spot.X / 2048f * 41f / scale + 1f;
                y = spot.Z / 2048f * 41f / scale + 1f;
            }

            yield return new Node(
                spot.RowId,
                Jobs.Fisher,
                territoryId,
                territory.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                spot.PlaceName.ValueNullable?.Name.ExtractText() ?? "",
                spot.GatheringLevel,
                catches,
                1,
                x,
                y,
                true);
        }
    }

    /// <summary>
    /// Regular materials and fish can be sold on the market board. Items with
    /// no market category (quest and event deliveries) only show on nodes while
    /// you hold their quest: leave them out.
    /// </summary>
    private static bool IsRegular(Item item) => item.ItemSearchCategory.RowId != 0;

    /// <summary>World X or Z to the map coordinate the game shows (1 to ~42).</summary>
    private static float WorldToMap(float value, short offset, ushort sizeFactor)
    {
        var c = sizeFactor / 100f;
        return 41f / c * (((value + offset) * c + 1024f) / 2048f) + 1f;
    }

    /// <summary>Map marker positions are in 2048-pixel map texture space.</summary>
    private static float ToMapCoord(short pixel, float scale) => pixel / 2048f * 41f / scale + 1f;

    /// <summary>
    /// City districts with only aethernet shards (Old Gridania, Limsa Lominsa
    /// Upper Decks...) are reached from their city's aetheryte.
    /// </summary>
    private static void AddCityShards(ExcelModule data, Dictionary<uint, List<uint>> byTerritory)
    {
        var sheet = data.GetSheet<Aetheryte>();
        var mainByGroup = sheet
            .Where(a => a.IsAetheryte && a.AethernetGroup != 0 && a.Territory.RowId != 0)
            .GroupBy(a => a.AethernetGroup)
            .ToDictionary(g => g.Key, g => g.First().RowId);
        foreach (var shard in sheet)
        {
            if (shard.IsAetheryte || shard.AethernetGroup == 0 || shard.Territory.RowId == 0) continue;
            if (byTerritory.ContainsKey(shard.Territory.RowId)) continue;
            if (mainByGroup.TryGetValue(shard.AethernetGroup, out var main))
                byTerritory[shard.Territory.RowId] = [main];
        }
    }

    /// <summary>Each aetheryte's place on its zone map, in map coordinates, from the map markers.</summary>
    private static Dictionary<uint, (float X, float Y)> BuildAetherytePositions(ExcelModule data)
    {
        // MapMarker.DataType 3: the marker is an aetheryte, DataKey its Aetheryte row.
        const byte AetheryteMarker = 3;
        var result = new Dictionary<uint, (float, float)>();
        var markers = data.GetSubrowSheet<MapMarker>();
        foreach (var map in data.GetSheet<Map>())
        {
            if (map.MapMarkerRange == 0 || !markers.TryGetRow(map.MapMarkerRange, out var rows)) continue;
            var scale = map.SizeFactor / 100f;
            if (scale <= 0) continue;
            foreach (var marker in rows)
            {
                if (marker.DataType != AetheryteMarker || marker.DataKey.RowId == 0) continue;
                result.TryAdd(marker.DataKey.RowId, (ToMapCoord(marker.X, scale), ToMapCoord(marker.Y, scale)));
            }
        }
        return result;
    }

    private static SupplyDuties BuildDuties(ExcelModule data)
    {
        var cells = new List<SupplyDutyCell>();
        foreach (var row in data.GetSheet<GCSupplyDuty>())
        {
            if (row.RowId == 0) continue;
            for (var col = 0; col < row.SupplyData.Count && col < Jobs.SupplyDutyColumns.Length; col++)
            {
                var supply = row.SupplyData[col];
                var list = new List<(uint, int)>();
                for (var k = 0; k < supply.Item.Count && k < supply.ItemCount.Count; k++)
                {
                    if (supply.Item[k].RowId != 0) list.Add((supply.Item[k].RowId, supply.ItemCount[k]));
                }
                cells.Add(new SupplyDutyCell((int)row.RowId, Jobs.SupplyDutyColumns[col], list));
            }
        }
        return new SupplyDuties(cells);
    }
}
