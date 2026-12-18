using BagAdvisor.Core;
using Dalamud.Plugin.Services;

namespace BagAdvisor;

/// <summary>
/// Keeps the advice for everything in your bags up to date, whether or not
/// the window is open, so tooltips can show it. Re-reads the bags once a
/// second and fetches prices when items aren't priced yet or the cache is old.
/// </summary>
internal sealed class AdviceService : IDisposable
{
    private static readonly TimeSpan Reanalyze = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryFetch = TimeSpan.FromMinutes(1);

    private readonly IFramework framework;
    private readonly Plugin plugin;
    private DateTime analyzedAt;
    private DateTime lastFetchAttempt;
    private Dictionary<(Bag, uint, bool, bool, bool), Advice> byStack = [];

    public AdviceService(IFramework framework, Plugin plugin)
    {
        this.framework = framework;
        this.plugin = plugin;
        framework.Update += OnUpdate;
    }

    /// <summary>Sorted by gil, then seals, then name.</summary>
    public IReadOnlyList<Advice> All { get; private set; } = [];
    public bool SaddlebagLoaded { get; private set; }
    public bool PremiumLoaded { get; private set; }
    public int PendingStash { get; private set; }

    /// <summary>Re-reads the bags on the next frame, e.g. after the keep list changes.</summary>
    public void Invalidate() => analyzedAt = DateTime.MinValue;

    /// <summary>Fetches prices now if any are missing or old, ignoring the once-a-minute retry limit.</summary>
    public void CheckPricesNow()
    {
        lastFetchAttempt = DateTime.MinValue;
        Invalidate();
    }

    /// <summary>Fetches prices for everything marketable in your bags, even if the cache is fresh.</summary>
    public void RefreshPrices()
    {
        if (plugin.SellWorld() is { } world && MarketableIds() is { Count: > 0 } ids) Fetch(world, ids);
    }

    /// <summary>The advice for the stack a slot belongs to.</summary>
    public Advice? For(BagSlot slot) =>
        slot.IsEmpty ? null : byStack.GetValueOrDefault((slot.Bag, slot.ItemId, slot.IsHq, slot.IsCollectable, slot.HasGlamour));

    /// <summary>Every stack of an item, any bag, when the exact slot isn't known.</summary>
    public IReadOnlyList<Advice> ForItem(uint itemId, bool hq) =>
        All.Where(a => a.Info.ItemId == itemId && a.Stack.IsHq == hq).ToList();

    private void OnUpdate(IFramework _)
    {
        if (DateTime.UtcNow - analyzedAt < Reanalyze) return;
        if (!plugin.IsLoggedIn || plugin.SellWorld() is not { } world)
        {
            analyzedAt = DateTime.UtcNow;
            All = [];
            byStack = [];
            return;
        }
        Analyze(world);
    }

    private void Analyze((string Name, uint? Id) world)
    {
        analyzedAt = DateTime.UtcNow;
        var slots = GameBags.ReadSlots();
        SaddlebagLoaded = slots.Any(s => s.Bag == Bag.Saddlebag);
        PremiumLoaded = slots.Any(s => s.Bag == Bag.PremiumSaddlebag);
        var protectedItems = GameBags.ProtectedItems();
        PendingStash = StashRunner.Plan(slots, protectedItems, plugin.Items.StackSize).Moves.Count;

        var prices = plugin.Prices.Snapshot is { } snap && snap.World == world.Name ? snap.Stats : null;
        var keep = plugin.Configuration.KeepItemIds;
        var options = plugin.Configuration.ToAdviceOptions();

        var list = new List<Advice>();
        foreach (var stack in Advisor.Group(slots))
        {
            if (plugin.Items.Get(stack.ItemId) is not { } info) continue;
            list.Add(Advisor.Classify(stack, info, prices, keep, protectedItems, options));
        }

        All = list
            .OrderByDescending(a => a.Gil)
            .ThenByDescending(a => a.Seals)
            .ThenBy(a => a.Info.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        byStack = list.ToDictionary(a => (a.Stack.Bag, a.Stack.ItemId, a.Stack.IsHq, a.Stack.IsCollectable, a.Stack.HasGlamour));

        // Fetch prices when items aren't covered yet, at most once a minute.
        var marketable = MarketableIds();
        var maxAge = TimeSpan.FromMinutes(plugin.Configuration.CacheMinutes);
        if (marketable.Count > 0 && !plugin.Prices.IsFetching &&
            DateTime.UtcNow - lastFetchAttempt > RetryFetch &&
            plugin.Prices.IsStale(world.Name, maxAge, marketable))
            Fetch(world, marketable);
    }

    private List<uint> MarketableIds() =>
        All.Where(a => a.Info.IsMarketable && !a.Info.IsUntradable).Select(a => a.Info.ItemId).Distinct().ToList();

    private void Fetch((string Name, uint? Id) world, IReadOnlyCollection<uint> ids)
    {
        lastFetchAttempt = DateTime.UtcNow;
        plugin.Prices.Refresh(world.Name, world.Id, ids);
    }

    public void Dispose() => framework.Update -= OnUpdate;
}
