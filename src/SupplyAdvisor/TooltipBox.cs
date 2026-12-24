using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Utility;
using Dalamud.Plugin.Services;

namespace SupplyAdvisor;

/// <summary>
/// A small box beside the game's item tooltip: where to get the hovered item
/// (or the ingredients of a craft) from vendors and monsters, and for fish,
/// the bait and who sells it. A tooltip can't hold a button, since it goes
/// away when the mouse moves, so the box points to the right-click entries
/// that teleport (<see cref="ItemMenu"/>). The game's tooltip is not changed.
/// </summary>
internal sealed class TooltipBox(Plugin plugin, IGameGui gameGui)
{
    private const string TooltipAddon = "ItemDetail";

    /// <summary>Places named per item; the right-click menu lists the rest.</summary>
    private const int PlacesShown = 2;

    private const ImGuiWindowFlags Flags =
        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings |
        ImGuiWindowFlags.NoMove;

    private static readonly Vector4 Dim = ImGuiColors.DalamudGrey;

    public void Draw()
    {
        if (!plugin.Configuration.TooltipInfo || !Plugin.PlayerState.IsLoaded) return;
        var tooltip = gameGui.GetAddonByName(TooltipAddon);
        if (tooltip.IsNull || !tooltip.IsVisible) return;

        var hovered = gameGui.HoveredItem;
        if (hovered == 0) return;
        var itemId = (uint)(hovered % 500_000);
        var lines = Lines(itemId);
        if (lines.Count == 0) return;

        // Beside the tooltip, on the right, or on the left when there's no room.
        // Bag Advisor uses the space under it.
        const float width = 320f;
        var viewport = ImGuiHelpers.MainViewport;
        var top = viewport.Pos + new Vector2(tooltip.X, tooltip.Y);
        var boxWidth = width * ImGuiHelpers.GlobalScale;
        var right = top + new Vector2(tooltip.ScaledSize.X, 0);
        var fitsRight = right.X + boxWidth <= viewport.Pos.X + viewport.Size.X;
        ImGui.SetNextWindowPos(fitsRight ? right : top, ImGuiCond.Always, fitsRight ? Vector2.Zero : new Vector2(1, 0));
        ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(boxWidth, float.MaxValue));
        ImGui.SetNextWindowBgAlpha(0.92f);

        if (ImGui.Begin("##SupplyAdvisorTooltip", Flags))
        {
            ImGui.PushTextWrapPos(boxWidth - ImGui.GetStyle().WindowPadding.X);
            foreach (var (color, text) in lines)
                ImGui.TextColored(color, text);
            ImGui.PopTextWrapPos();
        }
        ImGui.End();
    }

    private List<(Vector4 Color, string Text)> Lines(uint itemId)
    {
        var lines = new List<(Vector4, string)>();
        if (plugin.Facts.Get(itemId) is not { } facts) return lines;
        var locator = plugin.Locator;
        var menuEntries = new List<string>();

        var targets = locator.Targets(itemId);
        if (targets.Count > 0 && locator.AnyToShow(targets))
        {
            var own = targets.Count == 1 && targets[0].ItemId == itemId;
            foreach (var t in targets)
                AddPlaces(lines, t, own ? "" : $"{t.Name}: ");
            menuEntries.Add(own ? "Find source" : "Find materials");
        }

        if (ItemLocator.IsFish(facts))
        {
            var answer = locator.Bait(itemId, null, out var loading);
            if (loading)
            {
                lines.Add((Dim, "Looking up the bait..."));
            }
            else if (answer != null)
            {
                lines.Add((ImGuiColors.DalamudYellow, $"Bait: {answer.Bait.Describe()}"));
                foreach (var other in answer.Others.Take(2))
                    lines.Add((Dim, $"Some holes: {other.Describe()}"));
                var shop = answer.Shop;
                if (shop.Loading) lines.Add((Dim, $"Looking up who sells {shop.Name}..."));
                else if (locator.Vendors(shop).FirstOrDefault() is { } vendor)
                    lines.Add((vendor.CanGo ? ImGuiColors.HealerGreen : ImGuiColors.DalamudOrange,
                        $"Sold by {ItemLocator.Describe(vendor)}"));
                else if (shop.Error == null) lines.Add((Dim, $"No vendor known for {shop.Name}"));
                menuEntries.Add("Buy bait");
            }
        }

        if (lines.Count == 0) return lines;
        lines.Insert(0, (ImGuiColors.DalamudWhite, "Supply Advisor"));
        if (plugin.Configuration.ItemMenu && menuEntries.Count > 0)
            lines.Add((Dim, $"Right-click the item → {string.Join(" / ", menuEntries)} to teleport and flag it."));
        return lines;
    }

    private void AddPlaces(List<(Vector4, string)> lines, ItemLocator.Target t, string prefix)
    {
        if (t.Loading)
        {
            lines.Add((Dim, $"{prefix}looking up where to get it..."));
            return;
        }
        if (t.Error is { } error)
        {
            lines.Add((ImGuiColors.DalamudOrange, $"{prefix}{error}"));
            return;
        }
        var places = plugin.Locator.Destinations(t);
        foreach (var d in places.Take(PlacesShown))
        {
            var text = $"{prefix}{(d.IsVendor ? "Buy from" : "Drops from")} {ItemLocator.Describe(d)}";
            if (!d.CanGo && d.Problem != null) text += $" ({d.Problem})";
            lines.Add((d.CanGo ? ImGuiColors.HealerGreen : ImGuiColors.DalamudOrange, text));
        }
        if (places.Count > PlacesShown) lines.Add((Dim, $"{prefix}+{places.Count - PlacesShown} more places"));
    }
}
