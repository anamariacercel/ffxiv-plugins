namespace FarmAdvisor.Core;

/// <summary>Disciple-of-the-Land jobs the advisor ranks for.</summary>
public enum GatherJob
{
    Miner,
    Botanist,
    Fisher,
}

/// <summary>
/// One marketable item a gathering job can obtain, as read from the game's
/// sheets. An item can appear at several nodes; <see cref="Catalog.Merge"/>
/// collapses those into one entry per (item, job).
/// </summary>
/// <param name="Level">Required job level (GatheringItemLevel).</param>
/// <param name="Stars">Star rating. Starred items also gate on Gathering/Perception stats.</param>
/// <param name="IsHidden">Only appears after a reveal (e.g. a hidden node slot).</param>
/// <param name="IsTimedNode">
/// Only found on timed nodes: unspoiled, legendary or ephemeral. Available a few
/// in-game hours a day, and legendary ones also need a folklore tome.
/// </param>
public sealed record GatherableItem(
    uint ItemId,
    string Name,
    GatherJob Job,
    int Level,
    int Stars,
    bool IsHidden,
    bool IsTimedNode,
    uint StackSize);

/// <summary>
/// Market numbers for one item on the sell world, from Universalis's aggregated
/// endpoint. Gathered items are NQ-only since Endwalker, so only NQ is kept.
/// </summary>
/// <param name="MinListing">Cheapest current listing on the world, if any.</param>
/// <param name="AverageSalePrice">Average recent sale price on the world.</param>
/// <param name="DailySaleVelocity">Units sold per day on the world.</param>
public sealed record MarketStats(
    uint ItemId,
    double? MinListing,
    double? AverageSalePrice,
    double DailySaleVelocity,
    DateTimeOffset? LastUpload);

/// <summary>Market numbers for one item, both qualities (Bag Advisor prices HQ gear).</summary>
public sealed record TieredStats(MarketStats Nq, MarketStats Hq);

/// <summary>Which number the ranker used as the sell price.</summary>
public enum PriceSource
{
    /// <summary>The cheapest current listing: what you would undercut.</summary>
    LiveListing,

    /// <summary>The live listing was far above the average (bait), so the average was used.</summary>
    AverageBaitGuard,

    /// <summary>Nothing is listed right now, so the average sale price was used.</summary>
    AverageNoListings,
}

/// <summary>One ranked suggestion: what to gather and roughly what it earns per day.</summary>
/// <param name="UnitPrice">Sell price per unit before tax.</param>
/// <param name="SellableUnitsPerDay">Daily sales capped at <see cref="RankOptions.MaxUnitsPerDay"/>.</param>
/// <param name="GilPerDay">UnitPrice × (1 − tax) × SellableUnitsPerDay. The ranking key.</param>
public sealed record FarmRow(
    GatherableItem Item,
    double UnitPrice,
    PriceSource PriceSource,
    double? LiveListing,
    double? AverageSalePrice,
    double DailySaleVelocity,
    double SellableUnitsPerDay,
    double GilPerDay,
    DateTimeOffset? LastUpload);

public sealed record RankOptions
{
    /// <summary>Drop items selling fewer units per day than this.</summary>
    public double MinDailyVelocity { get; init; } = 1;

    /// <summary>
    /// Cap on the units per day one seller can realistically move. Without it,
    /// cheap mats that sell 20,000 a day would outrank everything on volume
    /// nobody could gather or sell alone.
    /// </summary>
    public double MaxUnitsPerDay { get; init; } = 500;

    /// <summary>A live listing above this multiple of the average sale price is treated as bait.</summary>
    public double BaitMultiplier { get; init; } = 5;

    /// <summary>Market board tax taken from each sale.</summary>
    public double TaxRate { get; init; } = 0.05;

    public bool IncludeTimedNodes { get; init; }
    public bool IncludeHiddenItems { get; init; } = true;

    /// <summary>Starred items have stat requirements the level check can't see.</summary>
    public bool IncludeStarred { get; init; }
}
