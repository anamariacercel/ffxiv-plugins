namespace FarmAdvisor.Core;

public static class Catalog
{
    /// <summary>
    /// Collapses node-level occurrences into one entry per (item, job).
    /// Keeps the lowest level and star count seen, and marks the item hidden or
    /// timed only if every occurrence is: one regular, visible node is enough
    /// to farm it normally.
    /// </summary>
    public static IReadOnlyList<GatherableItem> Merge(IEnumerable<GatherableItem> occurrences) =>
        occurrences
            .GroupBy(o => (o.ItemId, o.Job))
            .Select(g =>
            {
                var first = g.First();
                return first with
                {
                    Level = g.Min(o => o.Level),
                    Stars = g.Min(o => o.Stars),
                    IsHidden = g.All(o => o.IsHidden),
                    IsTimedNode = g.All(o => o.IsTimedNode),
                };
            })
            .ToList();
}
