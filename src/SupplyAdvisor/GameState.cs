using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Text.ReadOnly;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Everything read from game memory. Read-only: nothing here changes the
/// game. Call only from the framework (UI or update) thread.
/// </summary>
internal static unsafe class GameState
{
    /// <summary>The Grand Company supply, provisioning and expert delivery window.</summary>
    public const string SupplyListAddon = "GrandCompanySupplyList";

    /// <summary>The Timers window's detail view, which lists the day's supply and provisioning items.</summary>
    public const string TimersDetailAddon = "ContentsInfoDetail";

    private static readonly InventoryType[] Bags =
    [
        InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4,
        InventoryType.Crystals,
        InventoryType.SaddleBag1, InventoryType.SaddleBag2,
    ];

    private static readonly InventoryType[] PremiumSaddlebag =
        [InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];

    private static readonly InventoryType[] Armoury =
    [
        InventoryType.ArmoryMainHand, InventoryType.ArmoryOffHand, InventoryType.ArmoryHead,
        InventoryType.ArmoryBody, InventoryType.ArmoryHands, InventoryType.ArmoryLegs,
        InventoryType.ArmoryFeets, InventoryType.ArmoryEar, InventoryType.ArmoryNeck,
        InventoryType.ArmoryWrist, InventoryType.ArmoryRings,
    ];

    /// <summary>
    /// Units held per item, NQ and HQ together, in the inventory, crystal bag
    /// and saddlebag, and optionally the armoury chest (minus gearset pieces,
    /// which you'd not hand in). Collectables don't count: missions take
    /// regular items.
    /// </summary>
    public static Dictionary<uint, int> Holdings(bool includeArmoury, out bool saddlebagLoaded)
    {
        var held = new Dictionary<uint, int>();
        saddlebagLoaded = false;
        var im = InventoryManager.Instance();
        if (im == null) return held;

        void Read(InventoryType type, HashSet<uint>? skip)
        {
            var container = im->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) return;
            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item == null || item->ItemId == 0 || item->Quantity <= 0 || item->IsCollectable()) continue;
                if (skip != null && skip.Contains(item->ItemId)) continue;
                held[item->ItemId] = held.GetValueOrDefault(item->ItemId) + item->Quantity;
            }
        }

        foreach (var type in Bags) Read(type, null);
        var saddle = im->GetInventoryContainer(InventoryType.SaddleBag1);
        saddlebagLoaded = saddle != null && saddle->IsLoaded;

        // The premium pages read as loaded (and empty) without the companion subscription.
        var player = PlayerState.Instance();
        if (player != null && player->HasPremiumSaddlebag)
        {
            foreach (var type in PremiumSaddlebag) Read(type, null);
        }

        if (includeArmoury)
        {
            var gearsets = GearsetItems();
            foreach (var type in Armoury) Read(type, gearsets);
        }
        return held;
    }

    /// <summary>Base item ids of every piece in every gearset.</summary>
    private static HashSet<uint> GearsetItems()
    {
        var items = new HashSet<uint>();
        var module = RaptureGearsetModule.Instance();
        if (module == null) return items;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var entry = module->GetGearset(i);
            if (entry == null) continue;
            foreach (var item in entry->Items)
            {
                // Gearsets store HQ items as id + 1,000,000.
                var id = item.ItemId % 1_000_000;
                if (id != 0) items.Add(id);
            }
        }
        return items;
    }

    public static bool IsAetheryteUnlocked(uint aetheryteId)
    {
        var ui = UIState.Instance();
        return ui != null && ui->IsAetheryteUnlocked(aetheryteId);
    }

    public static bool IsAddonVisible(string name) => VisibleAddon(name) != null;

    private static AtkUnitBase* VisibleAddon(string name)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null) return null;
        var addon = manager->GetAddonByName(name, 1);
        return addon != null && addon->IsVisible ? addon : null;
    }

    /// <summary>
    /// The day's supply (crafter) and provisioning (gatherer) items, read from
    /// the Grand Company supply window's agent. Only read while that window
    /// is open: the agent's data isn't kept up to date otherwise.
    /// </summary>
    public static List<(uint ItemId, int Quantity, bool Provisioning)>? SupplyWindowItems()
    {
        if (VisibleAddon(SupplyListAddon) == null) return null;
        var agent = AgentGrandCompanySupply.Instance();
        if (agent == null || !agent->IsAgentActive() || agent->SupplyProvisioningData == null) return null;

        var items = new List<(uint, int, bool)>();
        var data = agent->SupplyProvisioningData;
        foreach (ref var item in data->SupplyData)
        {
            if (item.ItemId != 0) items.Add((item.ItemId, Math.Max(1, (int)item.NumRequested), false));
        }
        foreach (ref var item in data->ProvisioningData)
        {
            if (item.ItemId != 0) items.Add((item.ItemId, Math.Max(1, (int)item.NumRequested), true));
        }
        return items;
    }

    /// <summary>Every string in the Timers detail window, or null when it isn't open.</summary>
    public static List<string>? TimersDetailTexts() => AddonTexts(TimersDetailAddon);

    public static List<string>? AddonTexts(string addonName)
    {
        var addon = VisibleAddon(addonName);
        if (addon == null || addon->AtkValues == null) return null;
        var texts = new List<string>();
        for (var i = 0; i < addon->AtkValuesCount; i++)
        {
            var value = addon->AtkValues + i;
            if (value->Type is not (AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString)) continue;
            // Item names come wrapped in colour and glow codes: keep only the text.
            if (value->String.Value == null) continue;
            var text = new ReadOnlySeStringSpan(value->String.AsSpan()).ExtractText();
            if (!string.IsNullOrWhiteSpace(text)) texts.Add(text);
        }
        return texts;
    }
}
