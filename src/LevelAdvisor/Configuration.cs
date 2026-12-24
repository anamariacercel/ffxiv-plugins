using Dalamud.Configuration;

namespace LevelAdvisor;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>How many levels ahead to plan.</summary>
    public int LevelsAhead { get; set; } = 5;

    /// <summary>Only change zones when it saves more time than the teleport (counted as 90 seconds).</summary>
    public bool FewerZoneChanges { get; set; } = true;

    /// <summary>Extra EXP from food, Free Company actions or the like, in percent. Applied to gathers.</summary>
    public int ExtraExpPercent { get; set; }

    /// <summary>Use the EXP measured from your own gathers to correct the estimates.</summary>
    public bool UseCalibration { get; set; } = true;

    /// <summary>Taller buttons and rows, for touch screens and controllers (Steam Deck).</summary>
    public bool LargeControls { get; set; } = true;

    /// <summary>Measured ÷ expected EXP of recent gathers, per job.</summary>
    public Dictionary<uint, List<double>> Calibration { get; set; } = [];

    /// <summary>The last missions seen per character (by content id).</summary>
    public Dictionary<ulong, SavedDay> Missions { get; set; } = [];

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}

/// <summary>One character's Grand Company missions for one mission day.</summary>
[Serializable]
public sealed class SavedDay
{
    /// <summary>The 20:00 UTC reset that started the day these are for.</summary>
    public DateTimeOffset Day { get; set; }

    public List<SavedMission> Items { get; set; } = [];

    /// <summary>Jobs whose mission is turned in today: seen from the EXP, or ticked.</summary>
    public HashSet<uint> Done { get; set; } = [];
}

[Serializable]
public sealed class SavedMission
{
    public uint JobId { get; set; }
    public uint ItemId { get; set; }
    public int Quantity { get; set; }
}
