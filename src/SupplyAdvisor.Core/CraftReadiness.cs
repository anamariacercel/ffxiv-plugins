namespace SupplyAdvisor.Core;

/// <summary>How many of a row's crafts your bags can start right now.</summary>
/// <param name="CanCraft">Syntheses the ingredients you hold cover, at most <see cref="Crafts"/>.</param>
/// <param name="Crafts">Syntheses the plan wants.</param>
/// <param name="Missing">What's still short for all of them: ingredient and how many more.</param>
public sealed record CraftReadiness(int CanCraft, int Crafts, IReadOnlyList<Ingredient> Missing)
{
    public bool Ready => CanCraft >= Crafts;

    /// <summary>
    /// Checks one recipe against what you hold. Each row is checked on its
    /// own: two rows that use the same ingredient can each read as ready
    /// when your bags only cover one of them.
    /// </summary>
    public static CraftReadiness For(Recipe recipe, int crafts, Func<uint, int> held)
    {
        crafts = Math.Max(0, crafts);
        var canCraft = crafts;
        var missing = new List<Ingredient>();
        foreach (var ingredient in recipe.Ingredients)
        {
            if (ingredient.Amount <= 0) continue;
            var have = Math.Max(0, held(ingredient.ItemId));
            canCraft = Math.Min(canCraft, have / ingredient.Amount);
            var short_ = ingredient.Amount * crafts - have;
            if (short_ > 0) missing.Add(new Ingredient(ingredient.ItemId, short_));
        }
        return new CraftReadiness(canCraft, crafts, missing);
    }
}
