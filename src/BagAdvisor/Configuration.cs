using BagAdvisor.Core;
using Dalamud.Configuration;

namespace BagAdvisor;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>World to price against. Empty means your home world.</summary>
    public string WorldOverride { get; set; } = string.Empty;

    /// <summary>A stack is worth listing when it nets at least this much after tax.</summary>
    public float MinMarketGil { get; set; } = 2000;

    /// <summary>Items selling fewer units per day than this count as unsellable.</summary>
    public float MinDailyVelocity { get; set; } = 0.3f;

    /// <summary>Show the verdict under the game's item tooltip for items in your bags.</summary>
    public bool ShowOnTooltips { get; set; } = true;

    /// <summary>Keep items that can be stored in the Armoire.</summary>
    public bool KeepArmoireItems { get; set; } = true;

    /// <summary>Keep pieces of glamour dresser outfit sets.</summary>
    public bool KeepOutfitPieces { get; set; } = true;

    /// <summary>Prices older than this are refetched (checked once a minute while logged in).</summary>
    public int CacheMinutes { get; set; } = 30;

    /// <summary>Start stashing as soon as the saddlebag window opens.</summary>
    public bool AutoStashOnOpen { get; set; } = true;

    /// <summary>Pause between item moves, so the server keeps up.</summary>
    public int MoveDelayMs { get; set; } = 400;

    /// <summary>Items never flagged to sell, turn in or discard.</summary>
    public HashSet<uint> KeepItemIds { get; set; } = [];

    /// <summary>/itemsort conditions per target, e.g. "category asc, id asc".</summary>
    public Dictionary<string, string> SortConditions { get; set; } = new()
    {
        ["inventory"] = "category asc, id asc",
        ["armoury"] = "ilv des",
        ["saddlebag"] = "category asc, id asc",
        ["rightsaddlebag"] = "category asc, id asc",
    };

    public AdviceOptions ToAdviceOptions() => new()
    {
        MinMarketGil = MinMarketGil,
        MinDailyVelocity = MinDailyVelocity,
        KeepArmoireItems = KeepArmoireItems,
        KeepOutfitPieces = KeepOutfitPieces,
    };

    public string SortConditionFor(string target) =>
        SortConditions.TryGetValue(target, out var c) && !string.IsNullOrWhiteSpace(c) ? c : "id asc";

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
