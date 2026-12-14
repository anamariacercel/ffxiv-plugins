using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace FarmAdvisor.Windows;

public sealed class ConfigWindow : Window
{
    private readonly Configuration config;

    public ConfigWindow(Configuration config)
        : base("Farm Advisor Settings###FarmAdvisorConfig")
    {
        this.config = config;
        Size = new Vector2(420, 330);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var changed = false;

        var world = config.WorldOverride;
        if (ImGui.InputText("Sell world", ref world, 32))
        {
            config.WorldOverride = world;
            changed = true;
        }
        Hint("Leave empty to use your home world.");

        var minVel = config.MinDailyVelocity;
        if (ImGui.InputFloat("Min sold/day", ref minVel, 1, 5, "%.1f"))
        {
            config.MinDailyVelocity = Math.Max(0, minVel);
            changed = true;
        }

        var cap = config.MaxUnitsPerDay;
        if (ImGui.InputFloat("Max units you sell/day", ref cap, 50, 250, "%.0f"))
        {
            config.MaxUnitsPerDay = Math.Max(1, cap);
            changed = true;
        }
        Hint("Caps the volume credited to cheap, high-volume mats.");

        var timed = config.IncludeTimedNodes;
        if (ImGui.Checkbox("Include timed nodes (unspoiled / legendary / ephemeral / ocean fishing)", ref timed))
        {
            config.IncludeTimedNodes = timed;
            changed = true;
        }

        var hidden = config.IncludeHiddenItems;
        if (ImGui.Checkbox("Include hidden items", ref hidden))
        {
            config.IncludeHiddenItems = hidden;
            changed = true;
        }

        var starred = config.IncludeStarred;
        if (ImGui.Checkbox("Include starred items (stat-gated)", ref starred))
        {
            config.IncludeStarred = starred;
            changed = true;
        }

        var rows = config.MaxRows;
        if (ImGui.SliderInt("Rows shown", ref rows, 10, 200))
        {
            config.MaxRows = rows;
            changed = true;
        }

        var cache = config.CacheMinutes;
        if (ImGui.SliderInt("Price cache (minutes)", ref cache, 5, 240))
        {
            config.CacheMinutes = cache;
            changed = true;
        }

        if (changed) config.Save();
    }

    private static void Hint(string text) => ImGui.TextDisabled(text);
}
