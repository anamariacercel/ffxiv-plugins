using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Adds Supply Advisor entries to the game's right-click menu on items (the
/// crafting log, its material list, your bags, item search, chat links,
/// Timers), the way GatherBuddy adds "Gather":
/// <list type="bullet">
/// <item>"Find source": teleport to a vendor or the monsters that drop the
/// item and flag them; for a craft, the same for its ingredients you buy or farm.</item>
/// <item>"Buy bait", on fish: the bait to use and a teleport to a vendor of it.</item>
/// </list>
/// Each opens a submenu of places; picking one teleports there.
/// </summary>
internal sealed class ItemMenu : IDisposable
{
    /// <summary>Places listed per item in a submenu, at most.</summary>
    private const int PlacesPerItem = 8;

    /// <summary>UIColor row for the prefix letter, as other plugins use (GatherBuddy's is 42).</summary>
    private const ushort PrefixColor = 539;

    private readonly IContextMenu menu;
    private readonly Plugin plugin;

    public ItemMenu(IContextMenu menu, Plugin plugin)
    {
        this.menu = menu;
        this.plugin = plugin;
        menu.OnMenuOpened += OnMenuOpened;
    }

    public void Dispose() => menu.OnMenuOpened -= OnMenuOpened;

    private ItemLocator Locator => plugin.Locator;

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (!plugin.Configuration.ItemMenu) return;
        uint itemId;
        try
        {
            itemId = ItemIdOf(args);
        }
        catch (Exception e)
        {
            Plugin.Log.Debug($"Supply Advisor: couldn't read the item of the {args.AddonName} menu: {e.Message}");
            return;
        }
        if (itemId == 0 || plugin.Facts.Get(itemId) is not { } facts) return;

        var targets = Locator.Targets(itemId);
        if (targets.Count > 0 && Locator.AnyToShow(targets))
        {
            var own = targets.Count == 1 && targets[0].ItemId == itemId;
            args.AddMenuItem(new MenuItem
            {
                Name = own ? "Find source" : "Find materials",
                PrefixChar = 'S',
                PrefixColor = PrefixColor,
                IsSubmenu = true,
                OnClicked = a => OpenSources(a, targets),
            });
        }

        if (ItemLocator.IsFish(facts))
        {
            Locator.Bait(itemId, null, out var loading);
            var lookup = plugin.Sources.Get(itemId);
            if (loading || lookup.Error != null || lookup.Sources?.Baits.Count > 0)
            {
                args.AddMenuItem(new MenuItem
                {
                    Name = "Buy bait",
                    PrefixChar = 'S',
                    PrefixColor = PrefixColor,
                    IsSubmenu = true,
                    OnClicked = a => OpenBait(a, itemId),
                });
            }
        }
    }

    private void OpenSources(IMenuItemClickedArgs args, List<ItemLocator.Target> targets)
    {
        var items = new List<IMenuItem>();
        foreach (var t in targets)
        {
            var prefix = targets.Count > 1 ? $"{t.Name}: " : "";
            if (t.Loading)
            {
                items.Add(Info($"{prefix}still looking up, open the menu again in a moment"));
                continue;
            }
            if (t.Error is { } error)
            {
                items.Add(new MenuItem { Name = $"{prefix}{error}. Select to try again.", OnClicked = _ => plugin.Sources.Retry(t.ItemId) });
                continue;
            }
            var places = Locator.Destinations(t);
            if (places.Count == 0)
            {
                items.Add(Info($"{prefix}no vendor or monster known (market board, retainers...)"));
                continue;
            }
            foreach (var d in places.Take(PlacesPerItem))
                items.Add(Place(t.Name, $"{prefix}{(d.IsVendor ? "Buy from" : "Drops from")} ", d));
            if (places.Count > PlacesPerItem)
                items.Add(Info($"{prefix}...and {places.Count - PlacesPerItem} more in /gcsupply"));
        }
        args.OpenSubmenu(items);
    }

    private void OpenBait(IMenuItemClickedArgs args, uint fishId)
    {
        var items = new List<IMenuItem>();
        var lookup = plugin.Sources.Get(fishId);
        var answer = Locator.Bait(fishId, null, out var loading);
        if (loading)
            items.Add(Info("Still looking up the bait, open the menu again in a moment"));
        else if (lookup.Error is { } error)
            items.Add(new MenuItem { Name = $"{error}. Select to try again.", OnClicked = _ => plugin.Sources.Retry(fishId) });
        else if (answer == null)
            items.Add(Info("No bait known for this fish"));
        else
        {
            items.Add(Info($"Bait: {answer.Bait.Describe()}"));
            AddVendors(items, answer.Shop);
            foreach (var other in answer.Others.Take(2))
            {
                items.Add(Info($"Some holes: {other.Describe()}"));
                var name = plugin.Facts.NameOf(other.Bait.ItemId) ?? other.Bait.Name;
                AddVendors(items, new ItemLocator.Target(other.Bait.ItemId, name, plugin.Sources.Get(other.Bait.ItemId)), 3);
            }
        }
        args.OpenSubmenu(items);
    }

    private void AddVendors(List<IMenuItem> items, ItemLocator.Target shop, int max = PlacesPerItem)
    {
        if (shop.Loading)
        {
            items.Add(Info($"Looking up who sells {shop.Name}..."));
            return;
        }
        if (shop.Error is { } error)
        {
            items.Add(new MenuItem { Name = $"{error}. Select to try again.", OnClicked = _ => plugin.Sources.Retry(shop.ItemId) });
            return;
        }
        var vendors = Locator.Vendors(shop);
        if (vendors.Count == 0)
        {
            items.Add(Info($"No vendor known for {shop.Name}"));
            return;
        }
        foreach (var d in vendors.Take(max))
            items.Add(Place(shop.Name, "Buy from ", d));
    }

    /// <summary>A place to go: selecting it teleports and flags; greyed out when you can't go.</summary>
    private MenuItem Place(string itemName, string head, Destination d)
    {
        var label = head + ItemLocator.Describe(d);
        if (!d.CanGo && d.Problem != null) label += $" — {d.Problem}";
        return new MenuItem
        {
            Name = label,
            IsEnabled = d.CanGo,
            OnClicked = _ => Locator.Go(itemName, d),
        };
    }

    private static MenuItem Info(string text) => new() { Name = text, IsEnabled = false };

    /// <summary>
    /// The item the menu was opened on, without HQ or collectable offsets; 0
    /// when it isn't an item menu this knows. Each window keeps the item in its own agent.
    /// </summary>
    private static unsafe uint ItemIdOf(IMenuOpenedArgs args)
    {
        uint id;
        if (args.MenuType == ContextMenuType.Inventory)
        {
            id = args.Target is MenuTargetInventory { TargetItem: { } item } ? item.ItemId : 0;
        }
        else
        {
            id = args.AddonName switch
            {
                "RecipeNote" => AgentRecipeNote.Instance()->ContextMenuResultItemId,
                "RecipeTree" or "RecipeMaterialList" => AgentRecipeItemContext.Instance()->ResultItemId,
                "ContentsInfoDetail" => AgentContentsTimer.Instance()->ContextMenuItemId,
                "ItemSearch" => (uint)AgentContext.Instance()->UpdateCheckerParam,
                "ChatLog" => ChatLogItem(),
                _ => 0,
            };
        }
        return id switch
        {
            >= 1_000_000 => id - 1_000_000,
            >= 500_000 => id - 500_000,
            _ => id,
        };
    }

    /// <summary>The chat log keeps the item of an item link's menu, and after it what kind of link it was (3 = item).</summary>
    private static unsafe uint ChatLogItem()
    {
        var agent = AgentChatLog.Instance();
        if (agent == null) return 0;
        return *(uint*)((nint)(&agent->ContextItemId) + 8) == 3 ? agent->ContextItemId : 0;
    }
}
