namespace FarmAdvisor.Core;

/// <summary>
/// Ranks gatherable items by estimated gil per day on the sell world.
/// See docs/SCORING.md. The web tool port must follow the same rules.
/// </summary>
public static class FarmRanker
{
    public static IReadOnlyList<FarmRow> Rank(
        IEnumerable<GatherableItem> items,
        IReadOnlyDictionary<GatherJob, int> levels,
        IReadOnlyDictionary<uint, MarketStats> stats,
        RankOptions options)
    {
        var rows = new List<FarmRow>();
        foreach (var item in items)
        {
            if (!IsEligible(item, levels, options)) continue;
            if (!stats.TryGetValue(item.ItemId, out var s)) continue;
            if (s.DailySaleVelocity < options.MinDailyVelocity) continue;

            var price = ChoosePrice(s, options.BaitMultiplier);
            if (price is null) continue;

            var units = Math.Min(s.DailySaleVelocity, options.MaxUnitsPerDay);
            var gilPerDay = price.Value.Price * (1 - options.TaxRate) * units;

            rows.Add(new FarmRow(
                item,
                price.Value.Price,
                price.Value.Source,
                s.MinListing,
                s.AverageSalePrice,
                s.DailySaleVelocity,
                units,
                gilPerDay,
                s.LastUpload));
        }

        return rows.OrderByDescending(r => r.GilPerDay).ToList();
    }

    /// <summary>Level and node-type gates only, no market data. Also decides which items to price.</summary>
    public static bool IsEligible(GatherableItem item, IReadOnlyDictionary<GatherJob, int> levels, RankOptions options)
    {
        if (!levels.TryGetValue(item.Job, out var level) || item.Level > level) return false;
        if (item.IsTimedNode && !options.IncludeTimedNodes) return false;
        if (item.IsHidden && !options.IncludeHiddenItems) return false;
        if (item.Stars > 0 && !options.IncludeStarred) return false;
        return true;
    }

    /// <summary>
    /// The live listing is the price you would actually undercut, so it wins,
    /// unless it's more than <paramref name="baitMultiplier"/>× the average
    /// sale price: then it is bait nobody buys at, and the average is used.
    /// With no listings, the average is used.
    /// </summary>
    public static (double Price, PriceSource Source)? ChoosePrice(MarketStats s, double baitMultiplier)
    {
        var hasAverage = s.AverageSalePrice is double avg && avg > 0;

        if (s.MinListing is double live && live > 0)
        {
            if (hasAverage && live > s.AverageSalePrice!.Value * baitMultiplier)
                return (s.AverageSalePrice.Value, PriceSource.AverageBaitGuard);
            return (live, PriceSource.LiveListing);
        }

        return hasAverage ? (s.AverageSalePrice!.Value, PriceSource.AverageNoListings) : null;
    }
}
