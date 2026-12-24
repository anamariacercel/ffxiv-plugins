using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using SupplyAdvisor.Core;

namespace LevelAdvisor.Windows;

public sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("Level Advisor Settings###LevelAdvisorConfig")
    {
        this.plugin = plugin;
        Size = new Vector2(560, 400);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var changed = false;

        var ahead = config.LevelsAhead;
        if (ImGui.SliderInt("Levels to plan ahead", ref ahead, 1, 30))
        {
            config.LevelsAhead = ahead;
            changed = true;
        }

        var fewer = config.FewerZoneChanges;
        if (ImGui.Checkbox("Fewer zone changes", ref fewer))
        {
            config.FewerZoneChanges = fewer;
            changed = true;
        }
        ImGui.TextDisabled("Only move to a better spot in another zone when it saves more time than\n" +
                           "the teleport (about 90 seconds). Off: always move to the best spot.");

        var extra = config.ExtraExpPercent;
        if (ImGui.SliderInt("Extra EXP from food or buffs (%)", ref extra, 0, 100))
        {
            config.ExtraExpPercent = extra;
            changed = true;
        }
        ImGui.TextDisabled("Leave at 0 when EXP measurement is on: measured gathers already include buffs.");

        var calibration = config.UseCalibration;
        if (ImGui.Checkbox("Correct the estimates with your measured EXP per gather", ref calibration))
        {
            config.UseCalibration = calibration;
            changed = true;
        }
        ImGui.TextDisabled($"After {Core.Calibration.MinSamples} gathers on a job, the plan counts with what your gathers really give.");
        if (config.Calibration.Count > 0)
        {
            ImGui.TextDisabled("Measured: " + string.Join(", ", config.Calibration
                .Where(kv => kv.Value.Count > 0)
                .Select(kv => $"{Jobs.Abbrev(kv.Key)} {Core.Calibration.Factor(kv.Value):P0} ({kv.Value.Count})")));
            if (ImGui.Button("Forget measurements"))
            {
                config.Calibration.Clear();
                changed = true;
            }
        }

        var large = config.LargeControls;
        if (ImGui.Checkbox("Larger buttons and rows", ref large))
        {
            config.LargeControls = large;
            config.Save();
        }
        ImGui.TextDisabled("Easier to hit with a touch screen, trackpad or controller (Steam Deck).");

        if (!changed) return;
        config.Save();
        plugin.Planner.Refresh();
    }
}
