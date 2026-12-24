using Lumina.Excel;
using Lumina.Excel.Sheets;
using SupplyAdvisor.Core;
using Recipe = SupplyAdvisor.Core.Recipe;
using LuminaRecipe = Lumina.Excel.Sheets.Recipe;

namespace SupplyAdvisor;

/// <summary>
/// Recipes, gathering spots, vendor stock and the supply mission table, read
/// once from the game's own sheets (Lumina) so they match the installed patch.
/// </summary>
internal sealed class GameFacts : IItemFacts
{
    /// <summary>Item UI category of shards, crystals and clusters.</summary>
    private const uint CrystalCategory = 59;

    /// <summary>
    /// Zones with gathering points but no aetheryte of their own, and the zone
    /// whose aetheryte you reach them from.
    /// </summary>
    private static readonly Dictionary<uint, uint> ReachedFrom = new()
    {
        [399] = 478, // The Dravanian Hinterlands, from Idyllshire
    };

    private readonly ExcelModule data;
    private readonly Dictionary<uint, ItemFacts?> cache = [];
    private readonly Dictionary<uint, List<GatherSpot>> spots;
    private readonly Dictionary<uint, List<Recipe>> recipes;
    private readonly HashSet<uint> ingredients;
    private readonly HashSet<uint> vendorItems;
    private readonly Dictionary<uint, List<uint>> aetherytesByTerritory;
    private readonly Dictionary<uint, (float X, float Y)> aetherytePositions;
    private readonly Dictionary<uint, Place?> places = [];
    private Dictionary<uint, List<(uint Zone, uint Area)>>? huntingLog;
    private Dictionary<uint, HashSet<uint>>? fishingHoles;
    private readonly Dictionary<uint, Dictionary<uint, (float X, float Y)>> areaLabels = [];

    /// <param name="data">The game's sheets: Dalamud's <c>IDataManager.Excel</c>.</param>
    public GameFacts(ExcelModule data)
    {
        this.data = data;
        spots = BuildSpots(data);
        recipes = BuildRecipes(data);
        ingredients = recipes.Values.SelectMany(r => r).SelectMany(r => r.Ingredients).Select(i => i.ItemId).ToHashSet();
        vendorItems = BuildVendorItems(data);
        aetherytesByTerritory = data.GetSheet<Aetheryte>()
            .Where(a => a.IsAetheryte && a.Territory.RowId != 0)
            .GroupBy(a => a.Territory.RowId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.RowId).ToList());
        AddCityShards(data, aetherytesByTerritory);
        aetherytePositions = BuildAetherytePositions(data);
        Duties = BuildDuties(data);
    }

    public SupplyDuties Duties { get; }

    public int RecipeCount => recipes.Values.Sum(r => r.Count);

    public int GatherableCount => spots.Count;

    /// <summary>Some recipe uses the item: a crafting material.</summary>
    public bool IsIngredient(uint itemId) => ingredients.Contains(itemId);

    public ItemFacts? Get(uint itemId)
    {
        if (cache.TryGetValue(itemId, out var known)) return known;
        ItemFacts? facts = null;
        if (data.GetSheet<Item>().TryGetRow(itemId, out var item))
        {
            facts = new ItemFacts(
                itemId,
                item.Name.ExtractText(),
                item.ItemUICategory.RowId == CrystalCategory,
                vendorItems.Contains(itemId),
                recipes.TryGetValue(itemId, out var r) ? r : [],
                spots.TryGetValue(itemId, out var s) ? s : []);
        }
        cache[itemId] = facts;
        return facts;
    }

    public string? NameOf(uint itemId) => Get(itemId)?.Name;

    /// <summary>
    /// Whether you can reach a zone: one of its aetherytes is attuned. Zones
    /// with no aetheryte to check are Unknown and not flagged.
    /// </summary>
    public ZoneAccess Access(uint territoryId, Func<uint, bool> isAetheryteUnlocked)
    {
        if (territoryId == 0) return ZoneAccess.Unknown;
        var via = ReachedFrom.GetValueOrDefault(territoryId, territoryId);
        if (!aetherytesByTerritory.TryGetValue(via, out var aetherytes)) return ZoneAccess.Unknown;
        return aetherytes.Any(isAetheryteUnlocked) ? ZoneAccess.Unlocked : ZoneAccess.Locked;
    }

    /// <summary>
    /// The open-world zone a PlaceName (as Garland Tools gives it) stands for.
    /// InDuty when the only match is instanced: a dungeon or trial.
    /// </summary>
    public Place? PlaceFor(uint placeNameId)
    {
        if (placeNameId == 0) return null;
        if (places.TryGetValue(placeNameId, out var known)) return known;
        Place? place = null;
        if (data.GetSheet<PlaceName>().TryGetRow(placeNameId, out var placeName))
        {
            var name = placeName.Name.ExtractText();
            var candidates = data.GetSheet<TerritoryType>()
                .Where(t => t.PlaceName.RowId == placeNameId && t.Map.RowId != 0)
                .Select(t => (t.RowId, MapId: t.Map.RowId, InDuty: t.ContentFinderCondition.RowId != 0))
                .ToList();
            // An open-world zone with an aetheryte to teleport to, then any open-world zone, then a duty.
            var best = candidates
                .OrderBy(t => t.InDuty)
                .ThenBy(t => aetherytesByTerritory.ContainsKey(ReachedFrom.GetValueOrDefault(t.RowId, t.RowId)) ? 0 : 1)
                .ThenBy(t => t.RowId)
                .Select(t => (Found: true, t.RowId, t.MapId, t.InDuty))
                .FirstOrDefault();
            if (best.Found) place = new Place(best.RowId, best.MapId, placeNameId, name, best.InDuty);
        }
        places[placeNameId] = place;
        return place;
    }

    /// <summary>
    /// The attuned aetheryte to teleport to for a spot in a zone: the nearest
    /// one when the spot's map coordinates are known, else the zone's main one.
    /// Null when none is attuned or the zone has none.
    /// </summary>
    public uint? AetheryteFor(uint territoryId, float? x, float? y, Func<uint, bool> isAetheryteUnlocked)
    {
        var via = ReachedFrom.GetValueOrDefault(territoryId, territoryId);
        if (!aetherytesByTerritory.TryGetValue(via, out var aetherytes)) return null;
        var open = aetherytes.Where(isAetheryteUnlocked).ToList();
        if (open.Count == 0) return null;
        if (via != territoryId || x is not { } px || y is not { } py) return open[0];
        return open
            .OrderBy(a => aetherytePositions.TryGetValue(a, out var p)
                ? (p.X - px) * (p.X - px) + (p.Y - py) * (p.Y - py)
                : float.MaxValue)
            .First();
    }

    /// <summary>The FishingSpot rows (fishing holes) in a zone, to pick the bait used there.</summary>
    public IReadOnlyCollection<uint> FishingHolesIn(uint territoryId)
    {
        fishingHoles ??= data.GetSheet<FishingSpot>()
            .Where(s => s.TerritoryType.RowId != 0)
            .GroupBy(s => s.TerritoryType.RowId)
            .ToDictionary(g => g.Key, g => g.Select(s => s.RowId).ToHashSet());
        return fishingHoles.TryGetValue(territoryId, out var holes) ? holes : [];
    }

    /// <summary>
    /// Where the Hunting Log says a monster lives in a zone: the map label of
    /// that area (Bluefog, Dalamud's Talons...), in map coordinates. Only an
    /// approximation of the spawn, and only for monsters in the log.
    /// </summary>
    public (string Area, float X, float Y)? HuntingLogSpot(uint bnpcNameId, Place place)
    {
        huntingLog ??= BuildHuntingLog(data);
        if (!huntingLog.TryGetValue(bnpcNameId, out var entries)) return null;
        var labels = AreaLabels(place.MapId);
        foreach (var (zone, area) in entries)
        {
            if (zone != place.PlaceNameId || !labels.TryGetValue(area, out var at)) continue;
            var name = data.GetSheet<PlaceName>().TryGetRow(area, out var p) ? p.Name.ExtractText() : "";
            return (name, at.X, at.Y);
        }
        return null;
    }

    /// <summary>BNpcName to (zone, area) pairs from the Hunting Log, Grand Company and class logs alike.</summary>
    private static Dictionary<uint, List<(uint, uint)>> BuildHuntingLog(ExcelModule data)
    {
        var result = new Dictionary<uint, List<(uint, uint)>>();
        foreach (var row in data.GetSheet<MonsterNoteTarget>())
        {
            var name = row.BNpcName.RowId;
            if (name == 0) continue;
            for (var i = 0; i < row.PlaceNameZone.Count && i < row.PlaceNameLocation.Count; i++)
            {
                var zone = row.PlaceNameZone[i].RowId;
                var area = row.PlaceNameLocation[i].RowId;
                if (zone == 0 || area == 0) continue;
                if (!result.TryGetValue(name, out var list)) result[name] = list = [];
                if (!list.Contains((zone, area))) list.Add((zone, area));
            }
        }
        return result;
    }

    /// <summary>Area name labels on a map: PlaceName to its first label's position.</summary>
    private Dictionary<uint, (float X, float Y)> AreaLabels(uint mapId)
    {
        if (areaLabels.TryGetValue(mapId, out var known)) return known;
        var labels = new Dictionary<uint, (float, float)>();
        if (data.GetSheet<Map>().TryGetRow(mapId, out var map) && map.MapMarkerRange != 0 && map.SizeFactor > 0 &&
            data.GetSubrowSheet<MapMarker>().TryGetRow(map.MapMarkerRange, out var rows))
        {
            var scale = map.SizeFactor / 100f;
            foreach (var marker in rows)
            {
                if (marker.PlaceNameSubtext.RowId != 0)
                    labels.TryAdd(marker.PlaceNameSubtext.RowId, (ToMapCoord(marker.X, scale), ToMapCoord(marker.Y, scale)));
            }
        }
        areaLabels[mapId] = labels;
        return labels;
    }

    /// <summary>Map marker positions are in 2048-pixel map texture space.</summary>
    private static float ToMapCoord(short pixel, float scale) => pixel / 2048f * 41f / scale + 1f;

    public string AetheryteName(uint aetheryteId) =>
        data.GetSheet<Aetheryte>().TryGetRow(aetheryteId, out var a)
            ? a.PlaceName.ValueNullable?.Name.ExtractText() ?? $"Aetheryte #{aetheryteId}"
            : $"Aetheryte #{aetheryteId}";

    /// <summary>
    /// City districts with only aethernet shards (Limsa Lominsa Lower Decks,
    /// Old Gridania...) are reached from their city's aetheryte.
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

    // GatheringType rows: 0 Mining, 1 Quarrying, 2 Logging, 3 Harvesting.
    private static uint? JobFor(uint gatheringType) => gatheringType switch
    {
        0 or 1 => Jobs.Miner,
        2 or 3 => Jobs.Botanist,
        _ => null,
    };

    private static Dictionary<uint, List<GatherSpot>> BuildSpots(ExcelModule data)
    {
        var result = new Dictionary<uint, HashSet<GatherSpot>>();
        var territories = data.GetSheet<TerritoryType>();

        string ZoneName(uint territoryId) =>
            territories.TryGetRow(territoryId, out var t) ? t.PlaceName.ValueNullable?.Name.ExtractText() ?? "" : "";

        void Add(uint itemId, uint job, GatheringItemLevelConvertTable? level, bool hidden, bool timed, uint territoryId, string? zone = null)
        {
            if (itemId == 0 || level is not { } lvl) return;
            var spot = new GatherSpot(job, lvl.GatheringItemLevel, lvl.Stars, hidden, timed, territoryId, zone ?? ZoneName(territoryId));
            if (!result.TryGetValue(itemId, out var set)) result[itemId] = set = [];
            set.Add(spot);
        }

        // Mining and botany: GatheringPoint -> GatheringPointBase -> GatheringItem -> Item.
        var gatheringItems = data.GetSheet<GatheringItem>();
        var transients = data.GetSheet<GatheringPointTransient>();
        foreach (var point in data.GetSheet<GatheringPoint>())
        {
            var territoryId = point.TerritoryType.RowId;
            // Unused or cut nodes sit in territory 0 or 1 (a placeholder with no name).
            if (!territories.TryGetRow(territoryId, out var territory) || territory.PlaceName.RowId == 0) continue;
            // Instanced zones (the Diadem) can't be visited for a quick gather.
            if (territory.ContentFinderCondition.RowId != 0) continue;
            if (point.GatheringPointBase.ValueNullable is not { } pointBase) continue;
            if (JobFor(pointBase.GatheringType.RowId) is not { } job) continue;

            var timed = transients.TryGetRow(point.RowId, out var transient) &&
                        (transient.GatheringRarePopTimeTable.RowId != 0 || transient.EphemeralStartTime != 65535);

            foreach (var slot in pointBase.Item)
            {
                if (slot.RowId == 0 || !gatheringItems.TryGetRow(slot.RowId, out var gi)) continue;
                Add(gi.Item.RowId, job, gi.GatheringItemLevel.ValueNullable, gi.IsHidden, timed, territoryId);
            }
        }

        // Rod fishing: level from FishParameter, places from FishingSpot.
        var fishParams = new Dictionary<uint, FishParameter>();
        foreach (var fish in data.GetSheet<FishParameter>())
        {
            if (fish.IsInLog && fish.Item.RowId != 0) fishParams.TryAdd(fish.Item.RowId, fish);
        }
        var placed = new HashSet<uint>();
        foreach (var spot in data.GetSheet<FishingSpot>())
        {
            foreach (var item in spot.Item)
            {
                if (!fishParams.TryGetValue(item.RowId, out var fish)) continue;
                // Ocean fishing catches are only on the boat, every two hours: treat them as timed.
                var ocean = fish.OceanStars > 0;
                Add(item.RowId, Jobs.Fisher, fish.GatheringItemLevel.ValueNullable, fish.IsHidden, ocean,
                    spot.TerritoryType.RowId, ocean ? "Ocean fishing" : null);
                placed.Add(item.RowId);
            }
        }
        foreach (var (itemId, fish) in fishParams)
        {
            if (!placed.Contains(itemId))
                Add(itemId, Jobs.Fisher, fish.GatheringItemLevel.ValueNullable, fish.IsHidden, fish.OceanStars > 0, 0,
                    fish.OceanStars > 0 ? "Ocean fishing" : "");
        }

        // Spearfishing.
        foreach (var spear in data.GetSheet<SpearfishingItem>())
        {
            if (!spear.IsVisible) continue;
            Add(spear.Item.RowId, Jobs.Fisher, spear.GatheringItemLevel.ValueNullable, false, false, spear.TerritoryType.RowId);
        }

        return result.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
    }

    private static Dictionary<uint, List<Recipe>> BuildRecipes(ExcelModule data)
    {
        var result = new Dictionary<uint, List<Recipe>>();
        foreach (var row in data.GetSheet<LuminaRecipe>())
        {
            var itemId = row.ItemResult.RowId;
            if (itemId == 0 || row.CraftType.RowId > 7) continue;

            var ingredients = new List<Ingredient>();
            for (var i = 0; i < row.Ingredient.Count && i < row.AmountIngredient.Count; i++)
            {
                var id = row.Ingredient[i].RowId;
                var amount = row.AmountIngredient[i];
                if (id == 0 || id == uint.MaxValue || amount == 0) continue;
                ingredients.Add(new Ingredient(id, amount));
            }
            if (ingredients.Count == 0) continue;

            var recipe = new Recipe(
                row.RowId,
                itemId,
                Math.Max((byte)1, row.AmountResult),
                Jobs.FromCraftType(row.CraftType.RowId),
                row.RecipeLevelTable.ValueNullable?.ClassJobLevel ?? 0,
                ingredients);
            if (!result.TryGetValue(itemId, out var list)) result[itemId] = list = [];
            list.Add(recipe);
        }
        return result;
    }

    private static HashSet<uint> BuildVendorItems(ExcelModule data)
    {
        var result = new HashSet<uint>();
        foreach (var row in data.GetSubrowSheet<GilShopItem>())
        {
            foreach (var sub in row)
            {
                if (sub.Item.RowId != 0) result.Add(sub.Item.RowId);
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
                var items = new List<(uint, int)>();
                for (var k = 0; k < supply.Item.Count && k < supply.ItemCount.Count; k++)
                {
                    if (supply.Item[k].RowId != 0) items.Add((supply.Item[k].RowId, supply.ItemCount[k]));
                }
                cells.Add(new SupplyDutyCell((int)row.RowId, Jobs.SupplyDutyColumns[col], items));
            }
        }
        return new SupplyDuties(cells);
    }
}

/// <summary>A zone found from its PlaceName.</summary>
/// <param name="InDuty">Only in an instanced duty: no teleport there.</param>
internal sealed record Place(uint TerritoryId, uint MapId, uint PlaceNameId, string Zone, bool InDuty);
