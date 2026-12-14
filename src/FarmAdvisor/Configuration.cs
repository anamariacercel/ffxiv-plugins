using Dalamud.Configuration;
using FarmAdvisor.Core;

namespace FarmAdvisor;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>World to price against. Empty means your home world.</summary>
    public string WorldOverride { get; set; } = string.Empty;

    public float MinDailyVelocity { get; set; } = 1;
    public float MaxUnitsPerDay { get; set; } = 500;
    public bool IncludeTimedNodes { get; set; }
    public bool IncludeHiddenItems { get; set; } = true;
    public bool IncludeStarred { get; set; }
    public int MaxRows { get; set; } = 50;

    /// <summary>Prices older than this are refetched when the window opens.</summary>
    public int CacheMinutes { get; set; } = 30;

    public RankOptions ToRankOptions() => new()
    {
        MinDailyVelocity = MinDailyVelocity,
        MaxUnitsPerDay = MaxUnitsPerDay,
        IncludeTimedNodes = IncludeTimedNodes,
        IncludeHiddenItems = IncludeHiddenItems,
        IncludeStarred = IncludeStarred,
    };

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
