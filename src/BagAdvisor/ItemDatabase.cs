using BagAdvisor.Core;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace BagAdvisor;

/// <summary>Item facts from the game's own sheets (Lumina), cached by id.</summary>
internal sealed class ItemDatabase(IDataManager data)
{
    private readonly Dictionary<uint, ItemInfo?> cache = [];
    private HashSet<uint>? armoireItems;
    private HashSet<uint>? outfitItems;

    public ItemInfo? Get(uint itemId)
    {
        if (cache.TryGetValue(itemId, out var known)) return known;
        var info = Load(itemId);
        cache[itemId] = info;
        return info;
    }

    public uint StackSize(uint itemId) => Get(itemId)?.StackSize ?? 1;

    private ItemInfo? Load(uint itemId)
    {
        if (!data.GetExcelSheet<Item>().TryGetRow(itemId, out var row)) return null;

        var isEquipment = row.EquipSlotCategory.RowId != 0;
        var itemLevel = (int)row.LevelItem.RowId;

        // Expert delivery takes green (2) and blue (3) gear. The seals depend
        // on item level, from GCSupplyDutyReward. The in-game delivery list
        // stays the final word on what it accepts.
        uint seals = 0;
        if (isEquipment && row.Rarity is 2 or 3 && !row.IsCollectable &&
            data.GetExcelSheet<GCSupplyDutyReward>().TryGetRow((uint)itemLevel, out var reward))
            seals = reward.SealsExpertDelivery;

        return new ItemInfo(
            itemId,
            row.Name.ExtractText(),
            row.ItemUICategory.ValueNullable?.Name.ExtractText() ?? string.Empty,
            Math.Max(1, row.StackSize),
            row.IsUntradable,
            row.ItemSearchCategory.RowId != 0,
            row.IsIndisposable,
            row.PriceLow,
            isEquipment,
            itemLevel,
            seals,
            row.ItemAction.RowId != 0,
            row.IsGlamorous,
            ArmoireItems().Contains(itemId),
            OutfitItems().Contains(itemId));
    }

    /// <summary>Items the Armoire can store (the Cabinet sheet).</summary>
    private HashSet<uint> ArmoireItems() =>
        armoireItems ??= data.GetExcelSheet<Cabinet>()
            .Select(c => c.Item.RowId)
            .Where(id => id != 0)
            .ToHashSet();

    /// <summary>Pieces of glamour dresser outfit sets (MirageStoreSetItem).</summary>
    private HashSet<uint> OutfitItems()
    {
        if (outfitItems is not null) return outfitItems;
        outfitItems = [];
        foreach (var set in data.GetExcelSheet<MirageStoreSetItem>())
        {
            foreach (var piece in new[]
                     {
                         set.MainHand, set.OffHand, set.Head, set.Body, set.Hands, set.Legs, set.Feet,
                         set.Earrings, set.Necklace, set.Bracelets, set.Ring,
                     })
            {
                if (piece.RowId != 0) outfitItems.Add(piece.RowId);
            }
        }
        return outfitItems;
    }
}
