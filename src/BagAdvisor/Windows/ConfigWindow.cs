using System.Numerics;
using BagAdvisor.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BagAdvisor.Windows;

public sealed class ConfigWindow : Window
{
    private readonly Configuration config;

    public ConfigWindow(Configuration config)
        : base("Bag Advisor Settings###BagAdvisorConfig")
    {
        this.config = config;
        Size = new Vector2(460, 420);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var changed = false;

        ImGui.TextDisabled("Pricing");
        var world = config.WorldOverride;
        if (ImGui.InputText("Sell world", ref world, 32))
        {
            config.WorldOverride = world;
            changed = true;
        }
        Hint("Leave empty to use your home world.");

        var minGil = config.MinMarketGil;
        if (ImGui.InputFloat("Min gil per stack to list", ref minGil, 500, 5000, "%.0f"))
        {
            config.MinMarketGil = Math.Max(0, minGil);
            changed = true;
        }
        Hint("Below this, after tax, the item goes to Grand Company, vendor or trash.");

        var minVel = config.MinDailyVelocity;
        if (ImGui.InputFloat("Min sold/day", ref minVel, 0.1f, 1, "%.1f"))
        {
            config.MinDailyVelocity = Math.Max(0, minVel);
            changed = true;
        }

        var cache = config.CacheMinutes;
        if (ImGui.SliderInt("Price cache (minutes)", ref cache, 5, 240))
        {
            config.CacheMinutes = cache;
            changed = true;
        }

        var tooltips = config.ShowOnTooltips;
        if (ImGui.Checkbox("Show the verdict on item tooltips", ref tooltips))
        {
            config.ShowOnTooltips = tooltips;
            changed = true;
        }
        Hint("Hover an item in your inventory, armoury chest or saddlebag to see whether to sell, turn in, vendor, discard or keep it.");

        ImGui.Separator();
        ImGui.TextDisabled("Always kept");
        Hint("Gear you're wearing, every gearset piece, the glamours on them, glamoured or dyed pieces and glamour items are always kept. Worn, gearset and glamoured or dyed pieces are never moved to the saddlebag.");

        var armoire = config.KeepArmoireItems;
        if (ImGui.Checkbox("Keep items that can go in the Armoire", ref armoire))
        {
            config.KeepArmoireItems = armoire;
            changed = true;
        }

        var outfit = config.KeepOutfitPieces;
        if (ImGui.Checkbox("Keep pieces of glamour outfit sets", ref outfit))
        {
            config.KeepOutfitPieces = outfit;
            changed = true;
        }

        ImGui.Separator();
        ImGui.TextDisabled("Saddlebag");
        var auto = config.AutoStashOnOpen;
        if (ImGui.Checkbox("Stash automatically when I open the saddlebag", ref auto))
        {
            config.AutoStashOnOpen = auto;
            changed = true;
        }

        var delay = config.MoveDelayMs;
        if (ImGui.SliderInt("Delay between moves (ms)", ref delay, 150, 1500))
        {
            config.MoveDelayMs = delay;
            changed = true;
        }

        ImGui.Separator();
        ImGui.TextDisabled("Sorting (the game's /itemsort)");
        foreach (var (target, label) in ItemSort.Targets)
        {
            var text = config.SortConditionFor(target);
            if (ImGui.InputText(label, ref text, 128))
            {
                config.SortConditions[target] = text;
                changed = true;
            }
            if (ItemSort.ParseConditions(text, out var error) is null)
                ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), error ?? "Invalid.");
        }
        Hint("Comma-separated 'key asc|des'. Keys: " + string.Join(", ", ItemSort.Keys.Order()));

        ImGui.Separator();
        ImGui.Text($"Keep list: {config.KeepItemIds.Count} item(s)");
        ImGui.SameLine();
        if (config.KeepItemIds.Count > 0 && ImGui.SmallButton("Clear") && ImGui.GetIO().KeyCtrl)
        {
            config.KeepItemIds.Clear();
            changed = true;
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Hold Ctrl and click to clear.");

        if (changed) config.Save();
    }

    private static void Hint(string text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextDisabled(text);
        ImGui.PopTextWrapPos();
    }
}
