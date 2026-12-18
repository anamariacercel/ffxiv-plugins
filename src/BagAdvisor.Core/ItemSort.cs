namespace BagAdvisor.Core;

/// <summary>
/// Builds the game's own /itemsort commands. Sorting is done by the game
/// (clear, condition…, execute), so this only has to produce valid text.
/// Everything is checked against fixed lists, so a setting can never turn
/// into some other chat command.
/// </summary>
public static class ItemSort
{
    /// <summary>Sort targets the plugin offers, with the game's names for them.</summary>
    public static readonly IReadOnlyList<(string Target, string Label)> Targets =
    [
        ("inventory", "Inventory"),
        ("armoury", "Armoury chest"),
        ("saddlebag", "Saddlebag"),
        ("rightsaddlebag", "Saddlebag (premium page)"),
    ];

    /// <summary>Sort keys accepted by /itemsort condition.</summary>
    public static readonly IReadOnlySet<string> Keys = new HashSet<string>(StringComparer.Ordinal)
    {
        "id", "spiritbond", "category", "lv", "ilv", "stack", "hq", "materia",
        "pdamage", "mdamage", "delay", "autoattack", "blockrate", "blockstrength",
        "defense", "mdefense", "str", "dex", "vit", "int", "mnd",
        "craftsmanship", "control", "gathering", "perception",
    };

    /// <summary>
    /// Parses "category asc, id asc" into conditions. Returns null and an error
    /// for anything that isn't "key asc|des", comma-separated.
    /// </summary>
    public static IReadOnlyList<(string Key, bool Ascending)>? ParseConditions(string text, out string? error)
    {
        error = null;
        var result = new List<(string, bool)>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length is < 1 or > 2 || !Keys.Contains(words[0]))
            {
                error = $"Unknown sort key in '{part}'.";
                return null;
            }

            var order = words.Length == 2 ? words[1] : "asc";
            if (order is not ("asc" or "des"))
            {
                error = $"Order must be asc or des in '{part}'.";
                return null;
            }
            result.Add((words[0], order == "asc"));
        }

        if (result.Count == 0)
        {
            error = "Give at least one sort key.";
            return null;
        }
        return result;
    }

    /// <summary>The commands to send, in order: clear, one condition per key, execute.</summary>
    public static IReadOnlyList<string> Commands(string target, IReadOnlyList<(string Key, bool Ascending)> conditions)
    {
        if (!Targets.Any(t => t.Target == target))
            throw new ArgumentException($"Unknown sort target '{target}'.", nameof(target));

        var commands = new List<string> { $"/itemsort clear {target}" };
        foreach (var (key, asc) in conditions)
        {
            if (!Keys.Contains(key)) throw new ArgumentException($"Unknown sort key '{key}'.", nameof(conditions));
            commands.Add($"/itemsort condition {target} {key} {(asc ? "asc" : "des")}");
        }
        commands.Add($"/itemsort execute {target}");
        return commands;
    }
}
