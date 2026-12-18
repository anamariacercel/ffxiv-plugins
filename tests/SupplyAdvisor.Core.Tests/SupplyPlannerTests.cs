using SupplyAdvisor.Core;

namespace SupplyAdvisor.Core.Tests;

public class SupplyPlannerTests
{
    private const uint FireShard = 2;
    private const uint CopperOre = 5106;
    private const uint TinOre = 5107;
    private const uint BronzeIngot = 5056;
    private const uint BronzeRivets = 5094;
    private const uint BronzeHatchet = 2511;
    private const uint Beehive = 9000;
    private const uint Latex = 5261;
    private const uint Cobalt = 5114;
    private const uint Ice = 9001;

    private sealed class FakeFacts : IItemFacts
    {
        private readonly Dictionary<uint, ItemFacts> items = [];

        public FakeFacts Gatherable(uint id, string name, uint job, int level, uint zone = 1, bool timed = false, bool crystal = false, int stars = 0)
        {
            var spot = new GatherSpot(job, level, stars, false, timed, zone, $"Zone {zone}");
            items[id] = items.TryGetValue(id, out var known)
                ? known with { Spots = [.. known.Spots, spot] }
                : new ItemFacts(id, name, crystal, false, [], [spot]);
            return this;
        }

        public FakeFacts Craftable(uint id, string name, uint job, int level, int yield, params (uint Id, int Amount)[] ingredients)
        {
            var recipe = new Recipe(id * 10, id, yield, job, level, ingredients.Select(i => new Ingredient(i.Id, i.Amount)).ToList());
            items[id] = new ItemFacts(id, name, false, false, [recipe], []);
            return this;
        }

        public FakeFacts Other(uint id, string name, bool vendor)
        {
            items[id] = new ItemFacts(id, name, false, vendor, [], []);
            return this;
        }

        public ItemFacts? Get(uint itemId) => items.GetValueOrDefault(itemId);
    }

    private static FakeFacts Bronze() => new FakeFacts()
        .Gatherable(FireShard, "Fire Shard", Jobs.Miner, 1, crystal: true)
        .Gatherable(CopperOre, "Copper Ore", Jobs.Miner, 1)
        .Gatherable(TinOre, "Tin Ore", Jobs.Miner, 5, zone: 2)
        .Craftable(BronzeIngot, "Bronze Ingot", Jobs.Blacksmith, 1, 1, (CopperOre, 2), (TinOre, 1), (FireShard, 1))
        .Craftable(BronzeRivets, "Bronze Rivets", Jobs.Blacksmith, 5, 3, (BronzeIngot, 1), (FireShard, 1))
        .Craftable(BronzeHatchet, "Bronze Hatchet", Jobs.Blacksmith, 10, 1, (BronzeIngot, 2), (BronzeRivets, 2), (FireShard, 2));

    private static Character Char(Dictionary<uint, int>? held = null, Dictionary<uint, int>? levels = null, Func<uint, ZoneAccess>? zone = null) =>
        new(
            levels ?? new Dictionary<uint, int> { [Jobs.Miner] = 50, [Jobs.Botanist] = 50, [Jobs.Blacksmith] = 50 },
            held ?? [],
            zone ?? (_ => ZoneAccess.Unlocked));

    [Fact]
    public void Walks_the_recipe_tree_down_to_gathering()
    {
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], Bronze(), Char());

        // Hatchet: 2 ingots + 2 rivets. Rivets yield 3, so one craft (1 ingot). 3 ingots total.
        Assert.Equal(6, plan.Gather.Single(g => g.ItemId == CopperOre).Needed);
        Assert.Equal(3, plan.Gather.Single(g => g.ItemId == TinOre).Needed);
        // Shards: 3 ingots × 1, 1 rivet craft × 1, the hatchet's 2.
        Assert.Equal(3 + 1 + 2, plan.Crystals.Single().Needed);

        var crafts = plan.Crafts.ToDictionary(c => c.ItemId);
        Assert.Equal(BronzeIngot * 10, crafts[BronzeIngot].RecipeId);
        Assert.Equal(3, crafts[BronzeIngot].Crafts);
        Assert.Equal(1, crafts[BronzeRivets].Crafts);
        Assert.Equal(3, crafts[BronzeRivets].Makes);
        Assert.True(crafts[BronzeIngot].Step < crafts[BronzeRivets].Step);
        Assert.True(crafts[BronzeRivets].Step < crafts[BronzeHatchet].Step);
    }

    [Fact]
    public void Items_in_your_bags_are_not_gathered_again()
    {
        var held = new Dictionary<uint, int> { [CopperOre] = 4, [TinOre] = 10, [FireShard] = 999 };
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], Bronze(), Char(held));

        Assert.Equal(2, plan.Gather.Single().Needed);
        Assert.Equal(CopperOre, plan.Gather.Single().ItemId);
        Assert.Empty(plan.Crystals);
        Assert.Equal(3, plan.Covered.Single(c => c.ItemId == TinOre).Used);
    }

    [Fact]
    public void A_held_intermediate_cuts_its_whole_branch()
    {
        var held = new Dictionary<uint, int> { [BronzeIngot] = 3, [FireShard] = 999 };
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], Bronze(), Char(held));

        Assert.Empty(plan.Gather);
        Assert.DoesNotContain(plan.Crafts, c => c.ItemId == BronzeIngot);
    }

    [Fact]
    public void A_held_mission_item_needs_nothing()
    {
        var held = new Dictionary<uint, int> { [BronzeHatchet] = 1 };
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], Bronze(), Char(held));

        Assert.Empty(plan.Gather);
        Assert.Empty(plan.Crafts);
        Assert.Equal(0, plan.Missions.Single().Missing);
    }

    [Fact]
    public void Leftovers_from_a_multi_yield_craft_feed_later_needs()
    {
        // Two hatchets need 4 rivets: two crafts of 3, one spare, no third craft.
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 2)], Bronze(), Char());
        Assert.Equal(2, plan.Crafts.Single(c => c.ItemId == BronzeRivets).Crafts);
        Assert.Equal(4 + 2, plan.Crafts.Single(c => c.ItemId == BronzeIngot).Crafts);
    }

    [Fact]
    public void Shared_ingredients_add_up_across_missions()
    {
        var facts = Bronze().Gatherable(Latex, "Latex", Jobs.Botanist, 1);
        var plan = SupplyPlanner.Plan(
            [new Mission(Jobs.Blacksmith, BronzeIngot, 1), new Mission(Jobs.Miner, CopperOre, 10), new Mission(Jobs.Botanist, Latex, 10)],
            facts,
            Char(new Dictionary<uint, int> { [CopperOre] = 5 }));

        Assert.Equal(2 + 10 - 5, plan.Gather.Single(g => g.ItemId == CopperOre).Needed);
        Assert.Equal(10, plan.Gather.Single(g => g.ItemId == Latex).Needed);
    }

    [Fact]
    public void Flags_items_above_your_gathering_level()
    {
        var facts = new FakeFacts().Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 50);
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Miner, Cobalt, 10)], facts,
            Char(levels: new Dictionary<uint, int> { [Jobs.Miner] = 38 }));

        var line = plan.Gather.Single();
        Assert.True(line.Issues.HasFlag(GatherIssue.LevelTooLow));
        Assert.False(line.CanGather);
        Assert.Equal(38, line.YourLevel);
    }

    [Fact]
    public void Flags_a_job_you_have_not_unlocked()
    {
        var facts = new FakeFacts().Gatherable(Latex, "Latex", Jobs.Botanist, 1);
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Botanist, Latex, 10)], facts,
            Char(levels: new Dictionary<uint, int> { [Jobs.Miner] = 50 }));

        Assert.True(plan.Gather.Single().Issues.HasFlag(GatherIssue.JobLocked));
    }

    [Fact]
    public void Flags_zones_you_have_not_reached()
    {
        var facts = new FakeFacts().Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 40, zone: 7);
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Miner, Cobalt, 10)], facts,
            Char(zone: z => z == 7 ? ZoneAccess.Locked : ZoneAccess.Unlocked));

        Assert.True(plan.Gather.Single().Issues.HasFlag(GatherIssue.ZoneLocked));
    }

    [Fact]
    public void Prefers_a_spot_you_can_reach_over_a_lower_one_you_cannot()
    {
        var facts = new FakeFacts()
            .Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 40, zone: 7)
            .Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 45, zone: 8);
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Miner, Cobalt, 10)], facts,
            Char(zone: z => z == 7 ? ZoneAccess.Locked : ZoneAccess.Unlocked));

        var line = plan.Gather.Single();
        Assert.Equal(8u, line.Spot.TerritoryId);
        Assert.True(line.CanGather);
        Assert.Single(line.OtherSpots);
    }

    [Fact]
    public void Prefers_regular_nodes_over_timed_ones()
    {
        var facts = new FakeFacts()
            .Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 20, zone: 1, timed: true)
            .Gatherable(Cobalt, "Cobalt Ore", Jobs.Miner, 40, zone: 2);
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Miner, Cobalt, 1)], facts, Char());

        Assert.Equal(2u, plan.Gather.Single().Spot.TerritoryId);
        Assert.Equal(GatherIssue.None, plan.Gather.Single().Issues);
    }

    [Fact]
    public void Ungatherable_ingredients_are_listed_separately()
    {
        var facts = new FakeFacts()
            .Other(Beehive, "Beeswax", vendor: true)
            .Other(Ice, "Hard Leather", vendor: false)
            .Craftable(BronzeHatchet, "Thing", Jobs.Blacksmith, 1, 1, (Beehive, 2), (Ice, 1));
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], facts, Char());

        Assert.Empty(plan.Gather);
        Assert.True(plan.Other.Single(o => o.ItemId == Beehive).SoldByVendor);
        Assert.False(plan.Other.Single(o => o.ItemId == Ice).SoldByVendor);
    }

    [Fact]
    public void Flags_sub_crafts_above_your_crafter_level()
    {
        var plan = SupplyPlanner.Plan([new Mission(Jobs.Blacksmith, BronzeHatchet, 1)], Bronze(),
            Char(levels: new Dictionary<uint, int> { [Jobs.Miner] = 50, [Jobs.Blacksmith] = 3 }));

        Assert.True(plan.Crafts.Single(c => c.ItemId == BronzeRivets).LevelTooLow);
        Assert.False(plan.Crafts.Single(c => c.ItemId == BronzeIngot).LevelTooLow);
    }

    [Fact]
    public void Prefers_the_mission_jobs_recipe()
    {
        var a = new Recipe(1, 10, 1, Jobs.Armorer, 5, []);
        var b = new Recipe(2, 10, 1, Jobs.Blacksmith, 20, []);
        Assert.Equal(b, SupplyPlanner.ChooseRecipe([a, b], Jobs.Blacksmith, Char()));
        // Without a preference: one you have the level for, then the lowest.
        Assert.Equal(b, SupplyPlanner.ChooseRecipe([a, b], null, Char()));
        var both = Char(levels: new Dictionary<uint, int> { [Jobs.Armorer] = 50, [Jobs.Blacksmith] = 50 });
        Assert.Equal(a, SupplyPlanner.ChooseRecipe([a, b], null, both));
    }
}
