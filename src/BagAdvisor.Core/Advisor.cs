using FarmAdvisor.Core;

namespace BagAdvisor.Core;

/// <summary>
/// Decides what to do with each item in your bags. Rules, in order:
/// <list type="number">
/// <item>Kept: your keep list; gear you wear or that is in any gearset, and the
///   glamours on them; glamoured or dyed pieces; glamour items; Armoire and
///   outfit-set pieces (both optional); collectables.</item>
/// <item>Sell on the market board when the stack nets at least <see cref="AdviceOptions.MinMarketGil"/>
///   after tax, sells often enough, and beats the vendor.</item>
/// <item>Expert delivery when it is green or blue gear.</item>
/// <item>Usable items (potions, unlocks) and items that can't be discarded are kept.</item>
/// <item>Vendor when an NPC pays anything.</item>
/// <item>Otherwise trash.</item>
/// </list>
/// </summary>
public static class Advisor
{
    /// <summary>
    /// Sums slots of the same item, quality and bag. Glamoured or dyed pieces
    /// stay apart from plain copies. Empty slots are dropped.
    /// </summary>
    public static IReadOnlyList<ItemStack> Group(IEnumerable<BagSlot> slots) =>
        slots.Where(s => !s.IsEmpty)
            .GroupBy(s => (s.Bag, s.ItemId, s.IsHq, s.IsCollectable, s.HasGlamour))
            .Select(g => new ItemStack(
                g.Key.Bag, g.Key.ItemId, g.Key.IsHq, g.Key.IsCollectable,
                g.Sum(s => s.Quantity), g.Count(), g.Any(s => s.MateriaCount > 0), g.Key.HasGlamour))
            .ToList();

    /// <summary>
    /// Why an item must be kept whatever it is worth, or null. Shared with the
    /// saddlebag stash, which leaves these items where they are.
    /// </summary>
    /// <param name="protectedItems">Worn and gearset items (and their glamours), with the reason.</param>
    public static string? KeepReason(
        uint itemId,
        bool hasGlamour,
        ItemInfo? info,
        IReadOnlySet<uint> keep,
        IReadOnlyDictionary<uint, string> protectedItems,
        AdviceOptions options)
    {
        if (keep.Contains(itemId)) return "On your keep list";
        if (protectedItems.TryGetValue(itemId, out var why)) return why;
        if (hasGlamour) return "Glamoured or dyed";
        if (info is null) return null;
        if (info.IsGlamourItem) return "Glamour item";
        if (options.KeepArmoireItems && info.FitsArmoire) return "Can go in the Armoire";
        if (options.KeepOutfitPieces && info.InOutfitSet) return "Part of a glamour outfit set";
        return null;
    }

    /// <param name="prices">Market stats by item id; null when prices haven't been loaded.</param>
    /// <param name="keep">Item ids the player marked to always keep.</param>
    /// <param name="protectedItems">Worn and gearset items (and their glamours), with the reason.</param>
    public static Advice Classify(
        ItemStack stack,
        ItemInfo info,
        IReadOnlyDictionary<uint, TieredStats>? prices,
        IReadOnlySet<uint> keep,
        IReadOnlyDictionary<uint, string> protectedItems,
        AdviceOptions options)
    {
        Advice Make(Verdict v, string reason, double? unit = null, double gil = 0, uint seals = 0, double? velocity = null) =>
            new(stack, info, v, reason, unit, gil, seals, velocity);

        if (KeepReason(info.ItemId, stack.HasGlamour, info, keep, protectedItems, options) is { } keepReason)
            return Make(Verdict.Keep, keepReason);
        if (stack.IsCollectable) return Make(Verdict.Keep, "Collectable: turn in for scrips");

        var vendorGil = (double)info.VendorPrice * stack.Quantity;
        var canMarket = info.IsMarketable && !info.IsUntradable;

        double? unit = null;
        double? velocity = null;
        if (canMarket)
        {
            if (prices is null) return Make(Verdict.Unpriced, "Prices not loaded yet");

            if (prices.TryGetValue(info.ItemId, out var tiers) && PickTier(tiers, stack.IsHq) is { } stats)
            {
                velocity = stats.DailySaleVelocity;
                if (stats.DailySaleVelocity >= options.MinDailyVelocity &&
                    FarmRanker.ChoosePrice(stats, options.BaitMultiplier) is { } price)
                {
                    unit = price.Price;
                    var net = price.Price * (1 - options.TaxRate) * stack.Quantity;
                    if (net >= options.MinMarketGil && net > vendorGil)
                        return Make(Verdict.Sell, SellReason(stats), unit, net, velocity: velocity);
                }
            }
        }

        if (info.ExpertDeliverySeals > 0)
        {
            var reason = stack.HasMateria ? "Expert delivery (retrieve the materia first)" : "Expert delivery";
            return Make(Verdict.GrandCompany, reason, unit, seals: info.ExpertDeliverySeals * (uint)stack.Quantity, velocity: velocity);
        }

        if (info.IsUsable) return Make(Verdict.Keep, "Usable item", unit, velocity: velocity);

        if (vendorGil > 0)
            return Make(Verdict.Vendor, unit is null ? "No market value" : "Market value too low", unit, vendorGil, velocity: velocity);

        if (info.IsIndisposable) return Make(Verdict.Keep, "Can't be discarded", unit, velocity: velocity);

        return Make(Verdict.Trash, "No market, vendor or seal value", unit, velocity: velocity);
    }

    /// <summary>HQ stacks use HQ prices, falling back to NQ when HQ has no data.</summary>
    private static MarketStats? PickTier(TieredStats tiers, bool hq)
    {
        if (!hq) return tiers.Nq;
        var h = tiers.Hq;
        var hasHq = h.MinListing is > 0 || h.AverageSalePrice is > 0;
        return hasHq ? h : tiers.Nq;
    }

    private static string SellReason(MarketStats s) =>
        s.DailySaleVelocity >= 1 ? $"Sells {s.DailySaleVelocity:0.#}/day" : $"Sells ~{s.DailySaleVelocity * 7:0.#}/week";
}
