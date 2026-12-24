using Dalamud.Configuration;

namespace SupplyAdvisor;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Count crafted gear in the armoury chest (pieces in a gearset never count).</summary>
    public bool CountArmoury { get; set; } = true;

    /// <summary>When the day's missions aren't known yet, plan for every item each job could be asked for.</summary>
    public bool PlanAllCandidates { get; set; }

    /// <summary>Taller buttons, checkboxes and rows in the main window, for touch screens and controllers (Steam Deck).</summary>
    public bool LargeControls { get; set; } = true;

    /// <summary>"Find source" and "Buy bait" in the game's right-click menu on items.</summary>
    public bool ItemMenu { get; set; } = true;

    /// <summary>A box beside item tooltips saying where to get the item, and the bait for fish.</summary>
    public bool TooltipInfo { get; set; } = true;

    /// <summary>Jobs whose missions you don't do. Their missions stay listed but aren't planned.</summary>
    public HashSet<uint> SkippedJobs { get; set; } = [];

    /// <summary>The last missions seen per character (by content id).</summary>
    public Dictionary<ulong, SavedMissions> Missions { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}

/// <summary>One character's missions for one mission day.</summary>
[Serializable]
public sealed class SavedMissions
{
    /// <summary>The 20:00 UTC reset that started the day these are for.</summary>
    public DateTimeOffset Day { get; set; }

    /// <summary>Where they were read: the Grand Company window or the Timers window.</summary>
    public string Source { get; set; } = string.Empty;

    public DateTimeOffset SeenAt { get; set; }

    public List<SavedMission> Items { get; set; } = [];

    /// <summary>Jobs you've marked as turned in today.</summary>
    public HashSet<uint> Done { get; set; } = [];
}

[Serializable]
public sealed class SavedMission
{
    public uint JobId { get; set; }
    public uint ItemId { get; set; }
    public int Quantity { get; set; }
}
