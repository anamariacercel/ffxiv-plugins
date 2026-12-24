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
        Size = new Vector2(560, 380);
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

        var menu = config.ItemMenu;
        if (ImGui.Checkbox("Add \"Find source\" and \"Buy bait\" to item right-click menus", ref menu))
        {
            config.ItemMenu = menu;
            config.Save();
        }
        ImGui.TextDisabled("In the crafting log, your bags, item search and chat links: teleport to a vendor or\n" +
                           "the monsters that drop an item (or a craft's ingredients), or to a fish's bait vendor.");

        var tooltip = config.TooltipInfo;
        if (ImGui.Checkbox("Show where to get items beside their tooltips", ref tooltip))
        {
            config.TooltipInfo = tooltip;
            config.Save();
        }
        ImGui.TextDisabled("Vendors and monsters for bought or dropped items, and the bait for fish.");

        ImGui.Spacing();
        ImGui.TextDisabled("Skip a job with the Plan checkbox in the main window.");

        if (!changed) return;
        config.Save();
        plugin.Missions.Refresh();
    }
}
