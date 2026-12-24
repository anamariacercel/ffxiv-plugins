using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Answers "where do I get this?" for any item, outside the mission plan:
/// the vendors and monsters for an item you buy or farm, the same for the
/// ingredients of a craft, and the bait for a fish and who sells it. Used by
/// the right-click menu, the tooltip box and the Gather tab.
/// </summary>
internal sealed class ItemLocator(Plugin plugin)
{
    /// <summary>Ingredients of a craft looked at, at most, so the menu stays short.</summary>
    private const int MaxTargets = 4;

    /// <summary>An item to find, with its sources once looked up.</summary>
    public sealed record Target(uint ItemId, string Name, SourceService.Lookup Lookup)
    {
        public bool Loading => Lookup.Loading;
        public string? Error => Lookup.Error;
    }

    /// <summary>The bait to fish an item with, and where to buy it.</summary>
    /// <param name="Others">Other baits some fishing holes use instead.</param>
    public sealed record BaitAnswer(FishBait Bait, IReadOnlyList<FishBait> Others, Target Shop);

    /// <summary>
    /// Whether an item comes from vendors or monsters rather than a node or
    /// a craft: what the plan's "Buy / other" tab lists, plus anything NPCs sell.
    /// </summary>
    public static bool ComesFromSources(ItemFacts f) =>
        !f.IsCrystal && (f.SoldByVendor || (f.Recipes.Count == 0 && f.Spots.Count == 0));

    public static bool IsFish(ItemFacts f) => f.Spots.Any(s => s.JobId == Jobs.Fisher);

    /// <summary>
    /// The items whose vendors and monsters are worth showing for this one:
    /// the item itself when you buy or farm it, else the ingredients of its
    /// first recipe that you buy or farm (Boar Leather → Boar Hide). Starts
    /// their lookups. Empty for an item you only gather or craft from gathered things.
    /// </summary>
    public List<Target> Targets(uint itemId)
    {
        var facts = plugin.Facts.Get(itemId);
        if (facts == null) return [];
        // Only crafting materials: gear, food and the like would each cost a Garland Tools lookup on hover.
        if (ComesFromSources(facts)) return plugin.Facts.IsIngredient(itemId) ? [Make(facts)] : [];
        if (facts.Recipes.FirstOrDefault() is not { } recipe) return [];
        // Monster drops first: those are the ones you can't just buy on the way.
        return recipe.Ingredients
            .Select(i => plugin.Facts.Get(i.ItemId))
            .OfType<ItemFacts>()
            .Where(ComesFromSources)
            .OrderBy(f => f.SoldByVendor ? 1 : 0)
            .Take(MaxTargets)
            .Select(Make)
            .ToList();
    }

    private Target Make(ItemFacts f) => new(f.ItemId, f.Name, plugin.Sources.Get(f.ItemId));

    /// <summary>Every place to get a target, best first; empty while it loads.</summary>
    public List<Destination> Destinations(Target t) =>
        t.Lookup.Sources is { } s ? plugin.Travel.Destinations(s) : [];

    /// <summary>Whether anything is left to show: a lookup still running, failed, or with a place.</summary>
    public bool AnyToShow(List<Target> targets) =>
        targets.Any(t => t.Loading || t.Error != null || Destinations(t).Count > 0);

    /// <summary>
    /// The bait for a fish: the one used in <paramref name="territoryId"/>
    /// when given, else in the zone you're in, else the one most fishing holes
    /// use. Null while the fish's page loads, or when no bait is known (spearfishing).
    /// </summary>
    public BaitAnswer? Bait(uint fishId, uint? territoryId, out bool loading)
    {
        var lookup = plugin.Sources.Get(fishId);
        loading = lookup.Loading;
        if (lookup.Sources is not { } sources || sources.Baits.Count == 0) return null;

        IReadOnlyCollection<uint> holes = [];
        foreach (var zone in new[] { territoryId, Plugin.ClientState.TerritoryType })
        {
            if (zone is not { } z) continue;
            var inZone = plugin.Facts.FishingHolesIn(z);
            if (!sources.Baits.Any(b => inZone.Contains(b.SpotId))) continue;
            holes = inZone;
            break;
        }
        var best = sources.BaitFor(holes)!;
        var others = sources.DistinctBaits().Where(b => b.Key != best.Key).ToList();
        var bait = best.Bait;
        var name = plugin.Facts.NameOf(bait.ItemId) ?? bait.Name;
        return new BaitAnswer(best, others, new Target(bait.ItemId, name, plugin.Sources.Get(bait.ItemId)));
    }

    /// <summary>The vendors of a bait (or any item), best first.</summary>
    public List<Destination> Vendors(Target t) => Destinations(t).Where(d => d.IsVendor).ToList();

    /// <summary>Teleports and flags, and says in chat what went wrong when it can't (the menu has no status line).</summary>
    public void Go(string itemName, Destination d)
    {
        plugin.Travel.Go(itemName, d);
        if (!plugin.Travel.Succeeded && plugin.Travel.Status is { } status)
            Plugin.Chat.PrintError($"[Supply Advisor] {status}");
    }

    /// <summary>"Wild Boar (Lv 5) · Central Shroud (24.8, 21.1)".</summary>
    public static string Describe(Destination d) =>
        $"{d.Who}{(d.What.Length > 0 ? $" ({d.What})" : "")} · {d.Zone}{d.Coords}";
}
