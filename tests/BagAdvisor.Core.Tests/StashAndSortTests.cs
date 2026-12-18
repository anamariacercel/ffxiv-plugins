using BagAdvisor.Core;

namespace BagAdvisor.Core.Tests;

public class StashPlannerTests
{
    private const int Inv = 0, Saddle1 = 4000, Saddle2 = 4001;

    private static BagSlot Inventory(int slot, uint id, int qty, bool hq = false, bool collectable = false) =>
        new(Bag.Inventory, Inv, slot, id, qty, hq, collectable, 0);

    private static BagSlot Saddle(int container, int slot, uint id = 0, int qty = 0, bool hq = false) =>
        new(Bag.Saddlebag, container, slot, id, qty, hq, false, 0);

    private static StashPlan Plan(params BagSlot[] slots) => StashPlanner.Plan(slots, id => id >= 100 ? 1u : 999u);

    [Fact]
    public void Merges_onto_an_existing_saddlebag_stack()
    {
        var plan = Plan(Inventory(3, 5, 40), Saddle(Saddle1, 0, 5, 100), Saddle(Saddle1, 1));

        var m = Assert.Single(plan.Moves);
        Assert.Equal((Inv, 3, Saddle1, 0, true, 40), (m.SrcContainer, m.SrcSlot, m.DstContainer, m.DstSlot, m.Merge, m.Quantity));
    }

    [Fact]
    public void Ignores_items_the_saddlebag_does_not_hold()
    {
        Assert.Empty(Plan(Inventory(0, 6, 10), Saddle(Saddle1, 0, 5, 1), Saddle(Saddle1, 1)).Moves);
    }

    [Fact]
    public void Keeps_nq_and_hq_apart()
    {
        Assert.Empty(Plan(Inventory(0, 5, 10, hq: true), Saddle(Saddle1, 0, 5, 1), Saddle(Saddle1, 1)).Moves);
    }

    [Fact]
    public void Uses_an_empty_slot_on_the_same_page_when_the_stack_would_overflow()
    {
        var plan = Plan(
            Inventory(0, 5, 500),
            Saddle(Saddle1, 0, 5, 900), Saddle(Saddle2, 0), Saddle(Saddle1, 7));

        var m = Assert.Single(plan.Moves);
        Assert.Equal((Saddle1, 7, false), (m.DstContainer, m.DstSlot, m.Merge));
    }

    [Fact]
    public void Later_moves_see_earlier_ones()
    {
        // Two inventory stacks of 600 onto a saddlebag stack of 100 (max 999):
        // the first merges, the second needs the empty slot.
        var plan = Plan(
            Inventory(0, 5, 600), Inventory(1, 5, 600),
            Saddle(Saddle1, 0, 5, 100), Saddle(Saddle1, 1));

        Assert.Equal([true, false], plan.Moves.Select(m => m.Merge));
        Assert.Equal(1, plan.Moves[1].DstSlot);
    }

    [Fact]
    public void Non_stackable_duplicates_go_to_empty_slots_and_count_skips_when_full()
    {
        var plan = Plan(
            Inventory(0, 100, 1), Inventory(1, 100, 1),
            Saddle(Saddle1, 0, 100, 1), Saddle(Saddle1, 1));

        Assert.Single(plan.Moves);
        Assert.Equal(1, plan.SkippedNoRoom);
    }

    [Fact]
    public void Leaves_glamoured_pieces_and_skipped_items_alone()
    {
        var glamoured = new BagSlot(Bag.Inventory, Inv, 0, 100, 1, false, false, 0, HasGlamour: true);
        var gearsetPiece = Inventory(1, 101, 1);
        var plain = Inventory(2, 102, 1);

        var plan = StashPlanner.Plan(
            [glamoured, gearsetPiece, plain,
             Saddle(Saddle1, 0, 100, 1), Saddle(Saddle1, 1, 101, 1), Saddle(Saddle1, 2, 102, 1),
             Saddle(Saddle1, 3), Saddle(Saddle1, 4), Saddle(Saddle1, 5)],
            _ => 1u,
            skip: s => s.ItemId == 101);

        var m = Assert.Single(plan.Moves);
        Assert.Equal(102u, m.ItemId);
    }

    [Fact]
    public void Leaves_collectables_alone()
    {
        Assert.Empty(Plan(Inventory(0, 5, 1, collectable: true), Saddle(Saddle1, 0, 5, 1), Saddle(Saddle1, 1)).Moves);
    }
}

public class ItemSortTests
{
    [Fact]
    public void Builds_clear_conditions_execute()
    {
        var conditions = ItemSort.ParseConditions("category asc, ilv des", out var error);

        Assert.Null(error);
        Assert.Equal(
            ["/itemsort clear inventory", "/itemsort condition inventory category asc",
             "/itemsort condition inventory ilv des", "/itemsort execute inventory"],
            ItemSort.Commands("inventory", conditions!));
    }

    [Fact]
    public void Order_defaults_to_ascending()
    {
        Assert.Equal([("id", true)], ItemSort.ParseConditions(" ID ", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("price asc")]
    [InlineData("id up")]
    [InlineData("id asc /say hi")]
    public void Rejects_anything_outside_the_known_keys(string text)
    {
        Assert.Null(ItemSort.ParseConditions(text, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Rejects_unknown_targets()
    {
        Assert.Throws<ArgumentException>(() => ItemSort.Commands("retainer; /say hi", [("id", true)]));
    }
}
