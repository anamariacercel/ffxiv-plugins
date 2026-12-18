using BagAdvisor.Core;
using FarmAdvisor.Core;

namespace BagAdvisor.Core.Tests;

public class AdvisorTests
{
    private static readonly IReadOnlySet<uint> None = new HashSet<uint>();
    private static readonly IReadOnlyDictionary<uint, string> NoneProtected = new Dictionary<uint, string>();
    private static readonly AdviceOptions Options = new() { MinMarketGil = 2000, MinDailyVelocity = 0.3 };

    private static ItemInfo Info(uint id, bool marketable = true, bool untradable = false, uint vendor = 0,
        uint seals = 0, bool usable = false, bool indisposable = false, bool equipment = false,
        bool glamourItem = false, bool armoire = false, bool outfit = false) =>
        new(id, $"Item {id}", "Misc", 999, untradable, marketable, indisposable, vendor, equipment, 1, seals, usable,
            glamourItem, armoire, outfit);

    private static ItemStack Stack(uint id, int qty = 1, bool hq = false, bool collectable = false,
        bool materia = false, Bag bag = Bag.Inventory, bool glamour = false) =>
        new(bag, id, hq, collectable, qty, 1, materia, glamour);

    private static MarketStats Stats(uint id, double? live, double? avg, double velocity) =>
        new(id, live, avg, velocity, null);

    private static Dictionary<uint, TieredStats> Prices(uint id, MarketStats nq, MarketStats? hq = null) =>
        new() { [id] = new TieredStats(nq, hq ?? Stats(id, null, null, 0)) };

    private static Advice Classify(ItemStack s, ItemInfo i, IReadOnlyDictionary<uint, TieredStats>? prices,
        IReadOnlySet<uint>? keep = null, IReadOnlyDictionary<uint, string>? protectedItems = null,
        AdviceOptions? options = null) =>
        Advisor.Classify(s, i, prices, keep ?? None, protectedItems ?? NoneProtected, options ?? Options);

    [Fact]
    public void Sells_stacks_worth_listing_after_tax()
    {
        var a = Classify(Stack(1, qty: 10), Info(1, vendor: 5), Prices(1, Stats(1, 300, 300, 5)));

        Assert.Equal(Verdict.Sell, a.Verdict);
        Assert.Equal(300 * 0.95 * 10, a.Gil, 6);
        Assert.Equal(300, a.UnitPrice);
    }

    [Fact]
    public void Cheap_stacks_go_to_vendor_and_worthless_ones_to_trash()
    {
        var prices = Prices(1, Stats(1, 50, 50, 20));
        Assert.Equal(Verdict.Vendor, Classify(Stack(1, qty: 3), Info(1, vendor: 4), prices).Verdict);
        Assert.Equal(Verdict.Trash, Classify(Stack(1, qty: 3), Info(1, vendor: 0), prices).Verdict);
    }

    [Fact]
    public void Slow_sellers_are_not_listed()
    {
        var a = Classify(Stack(1), Info(1, vendor: 10), Prices(1, Stats(1, 50_000, 50_000, 0.1)));
        Assert.Equal(Verdict.Vendor, a.Verdict);
    }

    [Fact]
    public void Hq_stacks_use_hq_prices_and_fall_back_to_nq()
    {
        var withHq = Prices(1, Stats(1, 1000, 1000, 1), Stats(1, 9000, 9000, 1));
        Assert.Equal(9000, Classify(Stack(1, hq: true), Info(1), withHq).UnitPrice);

        var nqOnly = Prices(1, Stats(1, 3000, 3000, 1));
        Assert.Equal(3000, Classify(Stack(1, hq: true), Info(1), nqOnly).UnitPrice);
    }

    [Fact]
    public void Green_and_blue_gear_without_market_value_goes_to_grand_company()
    {
        var a = Classify(Stack(1, qty: 2, materia: true), Info(1, seals: 400, vendor: 100, equipment: true),
            Prices(1, Stats(1, 100, 100, 1)));

        Assert.Equal(Verdict.GrandCompany, a.Verdict);
        Assert.Equal(800u, a.Seals);
        Assert.Contains("materia", a.Reason);
    }

    [Fact]
    public void Untradable_items_skip_the_market()
    {
        var a = Classify(Stack(1), Info(1, untradable: true, vendor: 20), prices: null);
        Assert.Equal(Verdict.Vendor, a.Verdict);
    }

    [Fact]
    public void Marketable_items_wait_for_prices()
    {
        Assert.Equal(Verdict.Unpriced, Classify(Stack(1), Info(1, vendor: 20), prices: null).Verdict);
    }

    [Fact]
    public void Missing_market_data_counts_as_no_market()
    {
        var a = Classify(Stack(1), Info(1, vendor: 20), new Dictionary<uint, TieredStats>());
        Assert.Equal(Verdict.Vendor, a.Verdict);
        Assert.Equal("No market value", a.Reason);
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("gearset")]
    [InlineData("collectable")]
    [InlineData("usable")]
    [InlineData("indisposable")]
    [InlineData("glamoured")]
    [InlineData("glamourItem")]
    [InlineData("armoire")]
    [InlineData("outfit")]
    public void Protected_items_are_kept(string why)
    {
        var keep = why == "keep" ? new HashSet<uint> { 1 } : null;
        var worn = why == "gearset" ? new Dictionary<uint, string> { [1] = "In gearset 1" } : null;
        var stack = Stack(1, collectable: why == "collectable", glamour: why == "glamoured");
        // Usable and indisposable only win over vendor/trash; the others must
        // also beat a Grand Company turn-in, so give those seals.
        var lowRule = why is "usable" or "indisposable";
        var info = Info(1, marketable: false, seals: lowRule ? 0u : 100u, equipment: !lowRule,
            usable: why == "usable", indisposable: why == "indisposable",
            glamourItem: why == "glamourItem", armoire: why == "armoire", outfit: why == "outfit");

        Assert.Equal(Verdict.Keep, Classify(stack, info, prices: null, keep, worn).Verdict);
    }

    [Fact]
    public void Worn_and_gearset_items_beat_a_good_market_price_and_show_why()
    {
        var worn = new Dictionary<uint, string> { [1] = "Worn right now", [2] = "Glamour in gearset PLD" };
        var prices = Prices(1, Stats(1, 900_000, 900_000, 5));

        Assert.Equal("Worn right now", Classify(Stack(1), Info(1), prices, protectedItems: worn).Reason);
        Assert.Equal("Glamour in gearset PLD", Classify(Stack(2), Info(2), null, protectedItems: worn).Reason);
    }

    [Fact]
    public void Armoire_and_outfit_rules_can_be_turned_off()
    {
        var off = Options with { KeepArmoireItems = false, KeepOutfitPieces = false };
        var info = Info(1, marketable: false, vendor: 10, armoire: true, outfit: true);

        Assert.Equal(Verdict.Vendor, Classify(Stack(1), info, null, options: off).Verdict);
    }

    [Fact]
    public void Group_keeps_glamoured_copies_apart()
    {
        var stacks = Advisor.Group(
        [
            new BagSlot(Bag.Armoury, 3201, 0, 9, 1, false, false, 0, HasGlamour: true),
            new BagSlot(Bag.Armoury, 3201, 1, 9, 1, false, false, 0),
        ]);

        Assert.Equal(2, stacks.Count);
        Assert.Single(stacks, s => s.HasGlamour);
    }

    [Fact]
    public void Keep_list_beats_a_good_market_price()
    {
        var a = Classify(Stack(1), Info(1), Prices(1, Stats(1, 1_000_000, 1_000_000, 5)), keep: new HashSet<uint> { 1 });
        Assert.Equal(Verdict.Keep, a.Verdict);
    }

    [Fact]
    public void Group_sums_slots_by_bag_item_and_quality()
    {
        var stacks = Advisor.Group(
        [
            new BagSlot(Bag.Inventory, 0, 0, 5, 10, false, false, 0),
            new BagSlot(Bag.Inventory, 1, 3, 5, 7, false, false, 0),
            new BagSlot(Bag.Inventory, 1, 4, 5, 1, true, false, 0),
            new BagSlot(Bag.Saddlebag, 4000, 0, 5, 2, false, false, 0),
            new BagSlot(Bag.Inventory, 1, 5, 0, 0, false, false, 0),
        ]);

        Assert.Equal(3, stacks.Count);
        var nq = stacks.Single(s => s.Bag == Bag.Inventory && !s.IsHq);
        Assert.Equal(17, nq.Quantity);
        Assert.Equal(2, nq.Slots);
    }
}
