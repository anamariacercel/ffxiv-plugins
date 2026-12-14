using Dalamud.Plugin.Services;
using FarmAdvisor.Core;
using Lumina.Excel.Sheets;

namespace FarmAdvisor;

/// <summary>
/// Builds the list of marketable gatherable items from the game's own sheets
/// (Lumina), so it always matches the installed patch with no web lookup.
/// </summary>
internal static class GatherCatalog
{
    // GatheringType rows: 0 Mining, 1 Quarrying, 2 Logging, 3 Harvesting.
    // Spearfishing nodes (4/5) are covered by the SpearfishingItem sheet instead.
    private static GatherJob? JobFor(uint gatheringType) => gatheringType switch
    {
        0 or 1 => GatherJob.Miner,
        2 or 3 => GatherJob.Botanist,
        _ => null,
    };

    public static IReadOnlyList<GatherableItem> Build(IDataManager data)
    {
        var items = data.GetExcelSheet<Item>();
        var occurrences = new List<GatherableItem>();

        GatherableItem? Make(uint itemId, GatherJob job, GatheringItemLevelConvertTable? lvl, bool hidden, bool timed)
        {
            if (itemId == 0 || lvl is null) return null;
            if (!items.TryGetRow(itemId, out var item)) return null;
            if (item.IsUntradable || item.ItemSearchCategory.RowId == 0) return null; // not sellable on the MB
            var name = item.Name.ExtractText();
            if (string.IsNullOrWhiteSpace(name)) return null;
            return new GatherableItem(itemId, name, job, lvl.Value.GatheringItemLevel, lvl.Value.Stars, hidden, timed, item.StackSize);
        }

        // Mining and botany: GatheringPoint -> GatheringPointBase -> GatheringItem -> Item.
        var gatheringItems = data.GetExcelSheet<GatheringItem>();
        var transients = data.GetExcelSheet<GatheringPointTransient>();
        foreach (var point in data.GetExcelSheet<GatheringPoint>())
        {
            if (point.TerritoryType.RowId == 0) continue; // unused or cut nodes
            if (point.GatheringPointBase.ValueNullable is not { } pointBase) continue;
            if (JobFor(pointBase.GatheringType.RowId) is not { } job) continue;

            var timed = transients.TryGetRow(point.RowId, out var transient) &&
                        (transient.GatheringRarePopTimeTable.RowId != 0 || transient.EphemeralStartTime != 65535);

            foreach (var slot in pointBase.Item)
            {
                if (slot.RowId == 0 || !gatheringItems.TryGetRow(slot.RowId, out var gi)) continue;
                if (Make(gi.Item.RowId, job, gi.GatheringItemLevel.ValueNullable, gi.IsHidden, timed) is { } entry)
                    occurrences.Add(entry);
            }
        }

        // Rod fishing. Ocean fishing catches (OceanStars > 0) are level 1 but only
        // on the boat, which sails every two hours: treat them like timed nodes.
        foreach (var fish in data.GetExcelSheet<FishParameter>())
        {
            if (!fish.IsInLog) continue;
            if (Make(fish.Item.RowId, GatherJob.Fisher, fish.GatheringItemLevel.ValueNullable, fish.IsHidden, timed: fish.OceanStars > 0) is { } entry)
                occurrences.Add(entry);
        }

        // Spearfishing.
        foreach (var spear in data.GetExcelSheet<SpearfishingItem>())
        {
            if (!spear.IsVisible) continue;
            if (Make(spear.Item.RowId, GatherJob.Fisher, spear.GatheringItemLevel.ValueNullable, hidden: false, timed: false) is { } entry)
                occurrences.Add(entry);
        }

        return Catalog.Merge(occurrences);
    }
}
