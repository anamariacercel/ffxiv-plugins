using BagAdvisor.Core;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace BagAdvisor;

/// <summary>
/// Everything that touches game memory: reading bags and gearsets, moving an
/// item, and sending /itemsort. Call only from the framework (UI or update)
/// thread.
/// </summary>
internal static unsafe class GameBags
{
    /// <summary>The saddlebag window's addon name.</summary>
    public const string SaddlebagAddon = "InventoryBuddy";

    private static readonly (InventoryType Type, Bag Bag)[] Containers =
    [
        (InventoryType.Inventory1, Bag.Inventory),
        (InventoryType.Inventory2, Bag.Inventory),
        (InventoryType.Inventory3, Bag.Inventory),
        (InventoryType.Inventory4, Bag.Inventory),
        (InventoryType.ArmoryMainHand, Bag.Armoury),
        (InventoryType.ArmoryOffHand, Bag.Armoury),
        (InventoryType.ArmoryHead, Bag.Armoury),
        (InventoryType.ArmoryBody, Bag.Armoury),
        (InventoryType.ArmoryHands, Bag.Armoury),
        (InventoryType.ArmoryLegs, Bag.Armoury),
        (InventoryType.ArmoryFeets, Bag.Armoury),
        (InventoryType.ArmoryEar, Bag.Armoury),
        (InventoryType.ArmoryNeck, Bag.Armoury),
        (InventoryType.ArmoryWrist, Bag.Armoury),
        (InventoryType.ArmoryRings, Bag.Armoury),
        (InventoryType.SaddleBag1, Bag.Saddlebag),
        (InventoryType.SaddleBag2, Bag.Saddlebag),
        (InventoryType.PremiumSaddleBag1, Bag.PremiumSaddlebag),
        (InventoryType.PremiumSaddleBag2, Bag.PremiumSaddlebag),
    ];

    /// <summary>
    /// Every slot, empty ones included, of the bags the game has loaded. The
    /// saddlebag is only loaded once you have opened it this session.
    /// </summary>
    public static List<BagSlot> ReadSlots()
    {
        var slots = new List<BagSlot>();
        var im = InventoryManager.Instance();
        if (im == null) return slots;
        var hasPremium = HasPremiumSaddlebag();

        foreach (var (type, bag) in Containers)
        {
            // The premium pages read as loaded (and empty) even without the
            // companion subscription; the game rejects sorting or moving into them.
            if (bag == Bag.PremiumSaddlebag && !hasPremium) continue;
            var container = im->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded) continue;
            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item != null) slots.Add(ToSlot(bag, type, i, item));
            }
        }
        return slots;
    }

    /// <summary>True with the companion subscription's premium saddlebag.</summary>
    public static bool HasPremiumSaddlebag()
    {
        var state = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState.Instance();
        return state != null && state->HasPremiumSaddlebag;
    }

    /// <summary>
    /// The bag slot whose item tooltip is showing, or null when the tooltip
    /// isn't for one of the bags this plugin reads (market board, retainer,
    /// shop…) or the slot no longer holds the item.
    /// </summary>
    /// <param name="hoveringBagItem">True when the tooltip is for an item in any inventory slot.</param>
    /// <param name="isEquipped">True when it is for gear you're wearing.</param>
    public static BagSlot? HoveredSlot(out bool hoveringBagItem, out bool isEquipped)
    {
        hoveringBagItem = false;
        isEquipped = false;
        var agent = AgentItemDetail.Instance();
        if (agent == null || agent->DetailKind != DetailKind.InventoryItem) return null;
        hoveringBagItem = true;

        var type = (InventoryType)agent->TypeOrId;
        isEquipped = type == InventoryType.EquippedItems;
        if (!BagOf.TryGetValue(type, out var bag)) return null;
        var im = InventoryManager.Instance();
        if (im == null) return null;
        var item = im->GetInventorySlot(type, (int)agent->Index);
        if (item == null || item->ItemId == 0) return null;

        // The agent's id can carry the HQ (+1,000,000) or collectable
        // (+500,000) offset; a mismatch means we read the wrong slot.
        if (item->ItemId != agent->ItemId % 500_000) return null;
        return ToSlot(bag, type, (int)agent->Index, item);
    }

    /// <summary>What the game says the item tooltip is showing, for /bags debug.</summary>
    public static string DescribeHover()
    {
        var agent = AgentItemDetail.Instance();
        if (agent == null) return "no item-detail agent";
        var text = $"kind={agent->DetailKind} container={agent->TypeOrId} slot={agent->Index} agentItem={agent->ItemId}";
        var im = InventoryManager.Instance();
        if (agent->DetailKind == DetailKind.InventoryItem && im != null)
        {
            var item = im->GetInventorySlot((InventoryType)agent->TypeOrId, (int)agent->Index);
            text += item == null ? " slotItem=none" : $" slotItem={item->ItemId}x{item->Quantity}";
        }
        return text;
    }

    private static readonly Dictionary<InventoryType, Bag> BagOf = Containers.ToDictionary(c => c.Type, c => c.Bag);

    private static BagSlot ToSlot(Bag bag, InventoryType type, int index, InventoryItem* item)
    {
        var empty = item->ItemId == 0 || item->Quantity <= 0;
        return new BagSlot(
            bag,
            (int)type,
            index,
            empty ? 0 : item->ItemId,
            empty ? 0 : item->Quantity,
            !empty && item->IsHighQuality(),
            !empty && item->IsCollectable(),
            empty ? 0 : item->GetMateriaCount(),
            !empty && (item->GlamourId != 0 || item->GetStain(0) != 0 || item->GetStain(1) != 0));
    }

    /// <summary>
    /// Items that must never be suggested for sale or moved: what you are
    /// wearing, every piece of every gearset, and the glamours on both. Keyed
    /// by base item id (HQ and NQ alike), with the reason to show.
    /// </summary>
    public static Dictionary<uint, string> ProtectedItems()
    {
        var items = new Dictionary<uint, string>();
        void Add(uint id, string reason)
        {
            // Gearsets store HQ items as id + 1,000,000.
            id %= 1_000_000;
            if (id != 0) items.TryAdd(id, reason);
        }

        var im = InventoryManager.Instance();
        var worn = im == null ? null : im->GetInventoryContainer(InventoryType.EquippedItems);
        if (worn != null && worn->IsLoaded)
        {
            for (var i = 0; i < worn->Size; i++)
            {
                var item = worn->GetInventorySlot(i);
                if (item == null || item->ItemId == 0) continue;
                Add(item->ItemId, "Worn right now");
                Add(item->GlamourId, "Glamour on what you're wearing");
            }
        }

        var module = RaptureGearsetModule.Instance();
        if (module == null) return items;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var entry = module->GetGearset(i);
            if (entry == null) continue;
            var name = entry->NameString;
            foreach (var item in entry->Items)
            {
                Add(item.ItemId, $"In gearset {name}");
                Add(item.GlamourId, $"Glamour in gearset {name}");
            }
        }
        return items;
    }

    /// <summary>True when the slot still holds exactly what the move was planned for.</summary>
    public static bool StillMatches(Move move)
    {
        var im = InventoryManager.Instance();
        if (im == null) return false;
        var src = im->GetInventorySlot((InventoryType)move.SrcContainer, move.SrcSlot);
        var dst = im->GetInventorySlot((InventoryType)move.DstContainer, move.DstSlot);
        if (src == null || dst == null) return false;
        if (src->ItemId != move.ItemId || src->IsHighQuality() != move.IsHq || src->Quantity != move.Quantity) return false;
        return move.Merge ? dst->ItemId == move.ItemId && dst->IsHighQuality() == move.IsHq : dst->ItemId == 0;
    }

    /// <summary>Asks the game to move the slot. Whether it worked shows in the next read of the bags.</summary>
    public static void MoveItem(Move move)
    {
        var im = InventoryManager.Instance();
        if (im == null) return;
        var result = im->MoveItemSlot(
            (InventoryType)move.SrcContainer, (ushort)move.SrcSlot,
            (InventoryType)move.DstContainer, (ushort)move.DstSlot,
            true);
        Plugin.Log.Debug($"MoveItemSlot {move} -> {result}");
    }

    /// <summary>
    /// Sends one game text command, as if typed in chat. Only called with
    /// commands built by <see cref="ItemSort.Commands"/>, which are checked
    /// against fixed lists.
    /// </summary>
    public static void SendGameCommand(string command)
    {
        if (!command.StartsWith("/itemsort ", StringComparison.Ordinal) || command.Any(char.IsControl))
            throw new ArgumentException("Only /itemsort commands are sent.", nameof(command));

        var ui = UIModule.Instance();
        if (ui == null) return;
        var text = Utf8String.FromString(command);
        try
        {
            ui->ProcessChatBoxEntry(text, nint.Zero, false);
        }
        finally
        {
            text->Dtor(true);
        }
    }
}
