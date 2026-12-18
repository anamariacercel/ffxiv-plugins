using SupplyAdvisor.Core;

namespace SupplyAdvisor.Core.Tests;

public class CraftReadinessTests
{
    private const uint FireShard = 2;
    private const uint CopperOre = 5106;
    private const uint TinOre = 5107;

    // Bronze Ingot: 2 copper ore, 1 tin ore, 1 fire shard.
    private static readonly Recipe BronzeIngot = new(1, 5056, 1, Jobs.Blacksmith, 5,
        [new Ingredient(CopperOre, 2), new Ingredient(TinOre, 1), new Ingredient(FireShard, 1)]);

    private static Func<uint, int> Bags(params (uint Id, int Count)[] items) =>
        id => items.Where(i => i.Id == id).Sum(i => i.Count);

    [Fact]
    public void ReadyWhenEveryIngredientCoversAllCrafts()
    {
        var r = CraftReadiness.For(BronzeIngot, 3, Bags((CopperOre, 6), (TinOre, 3), (FireShard, 10)));
        Assert.True(r.Ready);
        Assert.Equal(3, r.CanCraft);
        Assert.Empty(r.Missing);
    }

    [Fact]
    public void PartlyReadyCountsWhatTheScarcestIngredientAllows()
    {
        var r = CraftReadiness.For(BronzeIngot, 3, Bags((CopperOre, 5), (TinOre, 3), (FireShard, 10)));
        Assert.False(r.Ready);
        Assert.Equal(2, r.CanCraft);
        Assert.Equal([new Ingredient(CopperOre, 1)], r.Missing);
    }

    [Fact]
    public void ListsEverythingShortForTheFullAmount()
    {
        var r = CraftReadiness.For(BronzeIngot, 2, Bags((CopperOre, 1)));
        Assert.Equal(0, r.CanCraft);
        Assert.Equal(
            [new Ingredient(CopperOre, 3), new Ingredient(TinOre, 2), new Ingredient(FireShard, 2)],
            r.Missing);
    }

    [Fact]
    public void NoCraftsIsTriviallyReady()
    {
        var r = CraftReadiness.For(BronzeIngot, 0, Bags());
        Assert.True(r.Ready);
        Assert.Empty(r.Missing);
    }
}
