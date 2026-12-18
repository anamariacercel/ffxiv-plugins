using System.Numerics;
using BagAdvisor.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;

namespace BagAdvisor;

/// <summary>
/// Shows the Bag Advisor verdict in a small box attached to the game's item
/// tooltip, when you hover an item in your inventory, armoury chest or
/// saddlebag. The box is drawn by the plugin next to the tooltip; the game's
/// own tooltip is not changed.
/// </summary>
internal sealed class TooltipOverlay(Plugin plugin)
{
    private const string TooltipAddon = "ItemDetail";

    private const ImGuiWindowFlags Flags =
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoMove;

    private string? lastDebug;

    /// <summary>When on, each change in what the tooltip shows is printed to chat (/bags debug).</summary>
    public bool Debug { get; set; }

    public void Draw()
    {
        if (!plugin.Configuration.ShowOnTooltips || !plugin.IsLoggedIn) return;

        var tooltip = Plugin.GameGui.GetAddonByName(TooltipAddon);
        var visible = !tooltip.IsNull && tooltip.IsVisible;
        var lines = visible ? Lines() : [];
        if (Debug) Report(visible, tooltip.IsNull, lines.Count);
        if (!visible || lines.Count == 0) return;

        // Below the tooltip, or above it when there's no room underneath.
        var viewport = ImGuiHelpers.MainViewport;
        var top = viewport.Pos + new Vector2(tooltip.X, tooltip.Y);
        var size = tooltip.ScaledSize;
        var below = top + new Vector2(0, size.Y);
        var estimatedHeight = lines.Count * ImGui.GetTextLineHeightWithSpacing() + ImGui.GetStyle().WindowPadding.Y * 2;
        var fitsBelow = below.Y + estimatedHeight <= viewport.Pos.Y + viewport.Size.Y;

        ImGui.SetNextWindowPos(fitsBelow ? below : top, ImGuiCond.Always, fitsBelow ? Vector2.Zero : new Vector2(0, 1));
        ImGui.SetNextWindowSizeConstraints(new Vector2(size.X, 0), new Vector2(Math.Max(size.X, 200), float.MaxValue));
        ImGui.SetNextWindowBgAlpha(0.92f);

        if (ImGui.Begin("##BagAdvisorTooltip", Flags))
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + Math.Max(size.X, 200) - ImGui.GetStyle().WindowPadding.X * 2);
            foreach (var (color, text) in lines)
            {
                if (color is { } c) ImGui.TextColored(c, text);
                else ImGui.TextDisabled(text);
            }
            ImGui.PopTextWrapPos();
        }
        ImGui.End();
    }

    private void Report(bool visible, bool addonMissing, int lineCount)
    {
        var text = addonMissing ? "tooltip window not found" :
            !visible ? "tooltip hidden" :
            $"{GameBags.DescribeHover()} hovered={Plugin.GameGui.HoveredItem} " +
            $"stacks={plugin.Advice.All.Count} lines={lineCount}";
        if (text == lastDebug) return;
        lastDebug = text;
        if (visible) Plugin.Chat.Print($"[Bag Advisor debug] {text}");
        Plugin.Log.Information($"Tooltip debug: {text}");
    }

    private List<(Vector4? Color, string Text)> Lines()
    {
        var lines = new List<(Vector4?, string)>();
        var slot = GameBags.HoveredSlot(out var hoveringBagItem, out var isEquipped);
        if (!hoveringBagItem) return lines;

        if (isEquipped)
        {
            lines.Add((ImGuiColors.ParsedBlue, "Bag Advisor: KEEP: don't sell"));
            lines.Add((null, "Worn right now"));
            return lines;
        }

        if (slot is not null && plugin.Advice.For(slot) is { } exact)
        {
            AddVerdict(lines, exact, bagLabel: null);
            return lines;
        }

        // Exact slot unknown, e.g. a retainer's copy: show the advice for the
        // copies in your own bags, labelled by bag so it can't be mistaken
        // for advice about the hovered copy.
        var hovered = Plugin.GameGui.HoveredItem;
        if (hovered == 0) return lines;
        var itemId = (uint)(hovered % 500_000);
        var hq = hovered is >= 1_000_000 and < 2_000_000;
        var all = plugin.Advice.ForItem(itemId, hq);
        if (all.Count == 0) return lines;

        lines.Add((ImGuiColors.DalamudWhite, "Bag Advisor, for the copies in your bags:"));
        foreach (var a in all)
            AddVerdict(lines, a, a.Stack.HasGlamour ? $"{BagLabel(a.Stack.Bag)} (glamoured)" : BagLabel(a.Stack.Bag));
        return lines;
    }

    private static void AddVerdict(List<(Vector4?, string)> lines, Advice a, string? bagLabel)
    {
        var prefix = bagLabel is null ? "Bag Advisor: " : $"{bagLabel}: ";
        var qty = a.Stack.Quantity > 1 ? $" for all {a.Stack.Quantity}" : string.Empty;
        var (color, headline) = a.Verdict switch
        {
            Verdict.Sell => (ImGuiColors.HealerGreen, $"Sell on the market board, ~{a.Gil:N0} gil{qty}"),
            Verdict.GrandCompany => (ImGuiColors.TankBlue, $"Grand Company expert delivery, {a.Seals:N0} seals"),
            Verdict.Vendor => (ImGuiColors.DalamudYellow, $"Sell to a vendor, {a.Gil:N0} gil{qty}"),
            Verdict.Trash => (ImGuiColors.DalamudRed, "Trash: safe to discard"),
            Verdict.Keep => (ImGuiColors.ParsedBlue, "KEEP: don't sell"),
            _ => (ImGuiColors.DalamudGrey, "Prices still loading"),
        };
        lines.Add((color, prefix + headline));

        var detail = a.Verdict == Verdict.Sell && a.UnitPrice is { } unit
            ? $"{unit:N0} each before tax · {a.Reason}"
            : a.Reason;
        lines.Add((null, bagLabel is null ? detail : $"  {detail}"));
    }

    private static string BagLabel(Bag bag) => bag switch
    {
        Bag.Inventory => "Inventory",
        Bag.Armoury => "Armoury",
        Bag.Saddlebag => "Saddlebag",
        _ => "Saddlebag+",
    };
}
