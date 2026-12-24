using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using LevelAdvisor.Core;
using Lumina.Excel.Sheets;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

/// <summary>
/// What the plugin reads about the character: levels and EXP of the crafters
/// and gatherers, rested EXP, Grand Company and gearsets. Read-only. Call only
/// from the framework (UI or update) thread.
/// </summary>
internal static unsafe class Player
{
    /// <summary>Crafters and gatherers you've unlocked, with level and EXP into the level.</summary>
    public static Dictionary<uint, JobState> Jobs()
    {
        var result = new Dictionary<uint, JobState>();
        var state = Plugin.PlayerState;
        if (!state.IsLoaded) return result;
        var classJobs = Plugin.DataManager.GetExcelSheet<ClassJob>();
        var rested = (long)state.BaseRestedExperience;
        foreach (var jobId in SupplyAdvisor.Core.Jobs.DisplayOrder)
        {
            if (!classJobs.TryGetRow(jobId, out var classJob)) continue;
            var level = (int)state.GetClassJobLevel(classJob);
            if (level <= 0) continue;
            result[jobId] = new JobState(jobId, level, Math.Max(0, state.GetClassJobExperience(classJob)), rested);
        }
        return result;
    }

    /// <summary>The job you're on now, or 0.</summary>
    public static uint CurrentJob => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ClassJob.RowId : 0;

    public static long Rested => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.BaseRestedExperience : 0;

    public static uint GrandCompany => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.GrandCompany.RowId : 0;

    /// <summary>
    /// The average equip level of the pieces in your first gearset for each
    /// job (soul crystal left out). Jobs without a gearset are missing.
    /// </summary>
    public static Dictionary<uint, (double Average, int Pieces)> GearLevels(Func<uint, int> equipLevel)
    {
        var result = new Dictionary<uint, (double, int)>();
        var module = RaptureGearsetModule.Instance();
        if (module == null) return result;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var entry = module->GetGearset(i);
            if (entry == null || result.ContainsKey(entry->ClassJob)) continue;
            var levels = new List<int>();
            var slot = 0;
            foreach (var item in entry->Items)
            {
                // The last slot is the soul crystal. Gearsets store HQ items as id + 1,000,000.
                var isSoulCrystal = slot++ == entry->Items.Length - 1;
                var id = item.ItemId % 1_000_000;
                if (id == 0 || isSoulCrystal) continue;
                var level = equipLevel(id);
                if (level > 0) levels.Add(level);
            }
            if (levels.Count > 0) result[entry->ClassJob] = (levels.Average(), levels.Count);
        }
        return result;
    }
}
