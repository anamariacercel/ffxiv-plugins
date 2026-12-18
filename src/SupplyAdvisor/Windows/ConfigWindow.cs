using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace SupplyAdvisor.Windows;

public sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin)
        : base("Supply Advisor Settings###SupplyAdvisorConfig")
    {
        this.plugin = plugin;
        Size = new Vector2(440, 260);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var config = plugin.Configuration;
        var changed = false;

        var armoury = config.CountArmoury;
        if (ImGui.Checkbox("Count crafted gear in the armoury chest", ref armoury))
        {
            config.CountArmoury = armoury;
            changed = true;
        }
        ImGui.TextDisabled("Pieces in a gearset never count.");

        var all = config.PlanAllCandidates;
        if (ImGui.Checkbox("Before today's missions are seen, plan for every possible item", ref all))
        {
            config.PlanAllCandidates = all;
            changed = true;
        }
        ImGui.TextDisabled("Each job has up to three possible items a day. This plans for all of them.");

        var large = config.LargeControls;
        if (ImGui.Checkbox("Larger buttons and rows", ref large))
        {
            config.LargeControls = large;
            config.Save();
        }
        ImGui.TextDisabled("Easier to hit with a touch screen, trackpad or controller (Steam Deck).");

        ImGui.Spacing();
        ImGui.TextDisabled("Skip a job with the Plan checkbox in the main window.");

        if (!changed) return;
        config.Save();
        plugin.Missions.Refresh();
    }
}
