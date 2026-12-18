namespace BagAdvisor.Core;

/// <summary>Which of your bags a slot belongs to.</summary>
public enum Bag
{
    Inventory,
    Armoury,
    Saddlebag,

    /// <summary>The second saddlebag page that comes with the companion subscription.</summary>
    PremiumSaddlebag,
}

/// <summary>
/// One inventory slot as read from the game. <see cref="ItemId"/> is 0 for an
/// empty slot. <see cref="Container"/> is the game's raw container id
/// (InventoryType), kept so a move can be sent back to the same place.
/// </summary>
/// <param name="HasGlamour">A glamour is cast on this piece, or it is dyed.</param>
public sealed record BagSlot(
    Bag Bag,
    int Container,
    int Slot,
    uint ItemId,
    int Quantity,
    bool IsHq,
    bool IsCollectable,
    int MateriaCount,
    bool HasGlamour = false)
{
    public bool IsEmpty => ItemId == 0;
    public static bool IsSaddlebag(Bag bag) => bag is Bag.Saddlebag or Bag.PremiumSaddlebag;
}

/// <summary>What the game's item sheet says about an item. Built by the plugin from Lumina.</summary>
/// <param name="VendorPrice">Gil an NPC vendor pays per NQ unit (0 when it can't be sold to a vendor).</param>
/// <param name="ExpertDeliverySeals">
/// Grand Company seals for an expert delivery, 0 when the item isn't eligible
/// (only green and blue gear is).
/// </param>
/// <param name="IsUsable">Has a use action: potions, food, unlocks for minions, mounts, etc.</param>
/// <param name="IsGlamourItem">Marked as a glamour item in the item sheet.</param>
/// <param name="FitsArmoire">Can be stored in the Armoire (event gear, artifact gear and the like).</param>
/// <param name="InOutfitSet">A piece of a glamour dresser outfit set.</param>
public sealed record ItemInfo(
    uint ItemId,
    string Name,
    string Category,
    uint StackSize,
    bool IsUntradable,
    bool IsMarketable,
    bool IsIndisposable,
    uint VendorPrice,
    bool IsEquipment,
    int ItemLevel,
    uint ExpertDeliverySeals,
    bool IsUsable,
    bool IsGlamourItem = false,
    bool FitsArmoire = false,
    bool InOutfitSet = false);

/// <summary>The same item (and quality) summed over every slot of one bag.</summary>
public sealed record ItemStack(
    Bag Bag,
    uint ItemId,
    bool IsHq,
    bool IsCollectable,
    int Quantity,
    int Slots,
    bool HasMateria,
    bool HasGlamour = false);

public enum Verdict
{
    /// <summary>Worth listing on the market board.</summary>
    Sell,

    /// <summary>Turn in as an expert delivery for Grand Company seals.</summary>
    GrandCompany,

    /// <summary>Not worth a market listing, but a vendor pays something.</summary>
    Vendor,

    /// <summary>No market, vendor or seal value. Safe to discard.</summary>
    Trash,

    /// <summary>Kept: keep list, worn or in a gearset, glamour, usable, collectable, etc.</summary>
    Keep,

    /// <summary>Marketable, but prices aren't loaded yet.</summary>
    Unpriced,
}

/// <param name="UnitPrice">Market price per unit before tax, when priced.</param>
/// <param name="Gil">Expected gil for the whole stack: after tax for Sell, vendor price for Vendor.</param>
/// <param name="Seals">Seals for Grand Company verdicts.</param>
public sealed record Advice(
    ItemStack Stack,
    ItemInfo Info,
    Verdict Verdict,
    string Reason,
    double? UnitPrice,
    double Gil,
    uint Seals,
    double? DailySaleVelocity);

public sealed record AdviceOptions
{
    /// <summary>A stack is worth listing when it nets at least this much after tax.</summary>
    public double MinMarketGil { get; init; } = 2000;

    /// <summary>Items selling fewer units per day than this count as unsellable.</summary>
    public double MinDailyVelocity { get; init; } = 0.3;

    /// <summary>Keep items that can be stored in the Armoire.</summary>
    public bool KeepArmoireItems { get; init; } = true;

    /// <summary>Keep pieces of glamour dresser outfit sets.</summary>
    public bool KeepOutfitPieces { get; init; } = true;

    public double BaitMultiplier { get; init; } = 5;
    public double TaxRate { get; init; } = 0.05;
}
