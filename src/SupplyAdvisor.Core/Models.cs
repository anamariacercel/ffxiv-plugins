namespace SupplyAdvisor.Core;

/// <summary>ClassJob row ids for the Disciples of the Hand and Land.</summary>
public static class Jobs
{
    public const uint Carpenter = 8;
    public const uint Blacksmith = 9;
    public const uint Armorer = 10;
    public const uint Goldsmith = 11;
    public const uint Leatherworker = 12;
    public const uint Weaver = 13;
    public const uint Alchemist = 14;
    public const uint Culinarian = 15;
    public const uint Miner = 16;
    public const uint Botanist = 17;
    public const uint Fisher = 18;

    /// <summary>
    /// The job of each column of GCSupplyDuty.SupplyData. Checked against the
    /// recipes of the items in each column (patch 7.x): the order is not the
    /// ClassJob order.
    /// </summary>
    public static readonly uint[] SupplyDutyColumns =
    [
        Carpenter, Culinarian, Alchemist, Armorer, Leatherworker, Goldsmith, Weaver, Blacksmith,
        Miner, Botanist, Fisher,
    ];

    /// <summary>Crafters first, then gatherers, in the order the game lists them.</summary>
    public static readonly uint[] DisplayOrder =
    [
        Carpenter, Blacksmith, Armorer, Goldsmith, Leatherworker, Weaver, Alchemist, Culinarian,
        Miner, Botanist, Fisher,
    ];

    public static bool IsCrafter(uint jobId) => jobId is >= Carpenter and <= Culinarian;

    public static bool IsGatherer(uint jobId) => jobId is >= Miner and <= Fisher;

    /// <summary>Recipe.CraftType rows 0-7 are CRP..CUL, in ClassJob order.</summary>
    public static uint FromCraftType(uint craftType) => craftType + Carpenter;

    public static string Abbrev(uint jobId) => jobId switch
    {
        Carpenter => "CRP",
        Blacksmith => "BSM",
        Armorer => "ARM",
        Goldsmith => "GSM",
        Leatherworker => "LTW",
        Weaver => "WVR",
        Alchemist => "ALC",
        Culinarian => "CUL",
        Miner => "MIN",
        Botanist => "BTN",
        Fisher => "FSH",
        _ => $"#{jobId}",
    };
}

public sealed record Ingredient(uint ItemId, int Amount);

/// <param name="Yield">Items made by one craft (AmountResult).</param>
/// <param name="Level">Crafter level the recipe needs.</param>
/// <param name="Ingredients">Every ingredient, crystals included.</param>
public sealed record Recipe(
    uint RecipeId,
    uint ResultItemId,
    int Yield,
    uint JobId,
    int Level,
    IReadOnlyList<Ingredient> Ingredients);

/// <summary>One place an item can be gathered.</summary>
/// <param name="JobId">Miner, Botanist or Fisher.</param>
/// <param name="Level">Gathering level the item needs here.</param>
/// <param name="Stars">Starred items also gate on Gathering/Perception.</param>
/// <param name="IsHidden">Only appears after a reveal.</param>
/// <param name="IsTimed">Unspoiled, legendary or ephemeral node, or ocean fishing.</param>
public sealed record GatherSpot(
    uint JobId,
    int Level,
    int Stars,
    bool IsHidden,
    bool IsTimed,
    uint TerritoryId,
    string Zone);

/// <summary>What the game data says about an item.</summary>
/// <param name="SoldByVendor">Some NPC sells it for gil.</param>
public sealed record ItemFacts(
    uint ItemId,
    string Name,
    bool IsCrystal,
    bool SoldByVendor,
    IReadOnlyList<Recipe> Recipes,
    IReadOnlyList<GatherSpot> Spots);

public interface IItemFacts
{
    ItemFacts? Get(uint itemId);
}

public enum ZoneAccess
{
    /// <summary>An aetheryte in the zone is attuned.</summary>
    Unlocked,

    /// <summary>The zone has aetherytes and none is attuned: you probably haven't reached it yet.</summary>
    Locked,

    /// <summary>The zone has no aetheryte to check.</summary>
    Unknown,
}

/// <summary>What the planner needs to know about the character.</summary>
/// <param name="Levels">ClassJob id → level. Missing or 0 means not unlocked.</param>
/// <param name="Holdings">Item id → units held (NQ and HQ together) in the bags that count.</param>
/// <param name="Zone">Whether a territory is reachable.</param>
public sealed record Character(
    IReadOnlyDictionary<uint, int> Levels,
    IReadOnlyDictionary<uint, int> Holdings,
    Func<uint, ZoneAccess> Zone)
{
    public int LevelOf(uint jobId) => Levels.TryGetValue(jobId, out var l) ? l : 0;

    public int Held(uint itemId) => Holdings.TryGetValue(itemId, out var n) ? n : 0;
}

/// <summary>One supply or provisioning request: the job it is for, the item and how many.</summary>
public sealed record Mission(uint JobId, uint ItemId, int Quantity);

/// <summary>Why a gather step can't be done right now, or what to know about it.</summary>
[Flags]
public enum GatherIssue
{
    None = 0,

    /// <summary>Miner/Botanist/Fisher isn't unlocked on this character.</summary>
    JobLocked = 1,

    /// <summary>Your gathering level is below the item's.</summary>
    LevelTooLow = 2,

    /// <summary>None of the item's zones has an attuned aetheryte.</summary>
    ZoneLocked = 4,

    /// <summary>Only on timed nodes (a few in-game hours a day).</summary>
    Timed = 8,

    /// <summary>Only after a reveal.</summary>
    Hidden = 16,

    /// <summary>Has Gathering/Perception requirements the level check can't see.</summary>
    Starred = 32,

    Blocking = JobLocked | LevelTooLow | ZoneLocked,
}

/// <summary>A mission with what you already hold of its item.</summary>
public sealed record MissionLine(Mission Mission, string ItemName, bool IsCraft, int Have)
{
    public int Missing => Math.Max(0, Mission.Quantity - Have);
}

/// <summary>An item to gather, after subtracting your bags.</summary>
/// <param name="Spot">The best place to gather it: one you can use if any.</param>
/// <param name="YourLevel">Your level on the spot's job.</param>
/// <param name="OtherSpots">The other places it can be gathered.</param>
public sealed record GatherLine(
    uint ItemId,
    string Name,
    int Needed,
    GatherSpot Spot,
    int YourLevel,
    GatherIssue Issues,
    bool AlsoSoldByVendor,
    IReadOnlyList<GatherSpot> OtherSpots)
{
    public bool CanGather => (Issues & GatherIssue.Blocking) == 0;
}

/// <summary>An ingredient that can't be gathered or crafted: buy it, or get it from monsters or elsewhere.</summary>
public sealed record OtherLine(uint ItemId, string Name, int Needed, bool SoldByVendor);

/// <summary>A craft to make on the way, after using what you already hold.</summary>
/// <param name="Crafts">Number of syntheses.</param>
/// <param name="Makes">Crafts × yield (can exceed what's needed).</param>
/// <param name="Step">1 = craft first (deepest ingredient), higher = later.</param>
/// <param name="RecipeId">The Recipe row, to open it in the crafting log.</param>
public sealed record CraftLine(
    uint RecipeId,
    uint ItemId,
    string Name,
    uint JobId,
    int RecipeLevel,
    int YourLevel,
    int Crafts,
    int Makes,
    int Step,
    bool AlsoSoldByVendor)
{
    public bool LevelTooLow => YourLevel < RecipeLevel;
}

/// <summary>An item the plan takes from your bags instead of making or gathering it.</summary>
public sealed record CoveredLine(uint ItemId, string Name, int Used, int Held);

public sealed record SupplyPlan(
    IReadOnlyList<MissionLine> Missions,
    IReadOnlyList<GatherLine> Gather,
    IReadOnlyList<GatherLine> Crystals,
    IReadOnlyList<OtherLine> Other,
    IReadOnlyList<CraftLine> Crafts,
    IReadOnlyList<CoveredLine> Covered)
{
    public static readonly SupplyPlan Empty = new([], [], [], [], [], []);
}
