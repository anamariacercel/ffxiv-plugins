namespace BagAdvisor.Core;

/// <summary>One slot-to-slot move to send to the game.</summary>
/// <param name="Merge">True when it lands on an existing stack, false for an empty slot.</param>
public sealed record Move(
    int SrcContainer,
    int SrcSlot,
    int DstContainer,
    int DstSlot,
    uint ItemId,
    bool IsHq,
    int Quantity,
    bool Merge);

public sealed record StashPlan(IReadOnlyList<Move> Moves, int SkippedNoRoom);

/// <summary>
/// Plans moving items from your inventory into the saddlebag when the
/// saddlebag already holds the same item (same quality). Collectables are
/// left alone, and so is the armoury chest. Glamoured or dyed pieces stay
/// put, and so does anything <c>skip</c> names (gearset pieces: moving one
/// to the saddlebag would break the gearset).
/// </summary>
public static class StashPlanner
{
    /// <param name="slots">Every inventory and saddlebag slot, empty ones included.</param>
    /// <param name="stackSize">Max stack size by item id.</param>
    /// <param name="skip">Inventory slots to leave where they are.</param>
    public static StashPlan Plan(IReadOnlyList<BagSlot> slots, Func<uint, uint> stackSize, Func<BagSlot, bool>? skip = null)
    {
        // Working copy of the saddlebag so later moves see earlier ones.
        var saddle = slots.Where(s => BagSlot.IsSaddlebag(s.Bag)).ToList();
        var stored = saddle.Where(s => !s.IsEmpty && !s.IsCollectable)
            .Select(s => (s.ItemId, s.IsHq))
            .ToHashSet();

        var moves = new List<Move>();
        var skipped = 0;

        var sources = slots
            .Where(s => s.Bag == Bag.Inventory && !s.IsEmpty && !s.IsCollectable && !s.HasGlamour &&
                        stored.Contains((s.ItemId, s.IsHq)) && skip?.Invoke(s) != true)
            .OrderBy(s => s.Container).ThenBy(s => s.Slot);

        foreach (var src in sources)
        {
            var max = (int)Math.Max(1, stackSize(src.ItemId));
            int target = -1;
            var merge = false;

            if (max > 1)
            {
                // A stack with room for all of it. Partial top-ups are avoided:
                // how the game splits an overflowing merge isn't guaranteed.
                target = saddle.FindIndex(d => !d.IsEmpty && !d.IsCollectable && d.ItemId == src.ItemId &&
                                               d.IsHq == src.IsHq && d.Quantity + src.Quantity <= max);
                merge = target >= 0;
            }

            if (target < 0)
            {
                // An empty slot, preferring the page that already holds the item.
                var homeContainer = saddle.First(d => !d.IsEmpty && d.ItemId == src.ItemId && d.IsHq == src.IsHq).Container;
                target = saddle.FindIndex(d => d.IsEmpty && d.Container == homeContainer);
                if (target < 0) target = saddle.FindIndex(d => d.IsEmpty);
            }

            if (target < 0)
            {
                skipped++;
                continue;
            }

            var dst = saddle[target];
            moves.Add(new Move(src.Container, src.Slot, dst.Container, dst.Slot, src.ItemId, src.IsHq, src.Quantity, merge));
            saddle[target] = merge
                ? dst with { Quantity = dst.Quantity + src.Quantity }
                : src with { Bag = dst.Bag, Container = dst.Container, Slot = dst.Slot };
        }

        return new StashPlan(moves, skipped);
    }
}
