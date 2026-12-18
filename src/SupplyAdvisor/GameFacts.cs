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
    private readonly HashSet<uint> vendorItems;
    private readonly Dictionary<uint, List<uint>> aetherytesByTerritory;

    /// <param name="data">The game's sheets: Dalamud's <c>IDataManager.Excel</c>.</param>
    public GameFacts(ExcelModule data)
    {
        this.data = data;
        spots = BuildSpots(data);
        recipes = BuildRecipes(data);
        vendorItems = BuildVendorItems(data);
        aetherytesByTerritory = data.GetSheet<Aetheryte>()
            .Where(a => a.IsAetheryte && a.Territory.RowId != 0)
            .GroupBy(a => a.Territory.RowId)
            .ToDictionary(g => g.Key, g => g.Select(a => a.RowId).ToList());
        Duties = BuildDuties(data);
    }

    public SupplyDuties Duties { get; }

    public int RecipeCount => recipes.Values.Sum(r => r.Count);

    public int GatherableCount => spots.Count;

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
