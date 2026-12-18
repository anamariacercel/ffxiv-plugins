using System.Numerics;
using BagAdvisor.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace BagAdvisor.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Warn = new(1f, 0.75f, 0.3f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.4f, 1f);

    private static readonly (Verdict Verdict, string Label, string Empty)[] Tabs =
    [
        (Verdict.Sell, "Market board", "Nothing worth listing right now."),
        (Verdict.GrandCompany, "Grand Company", "No green or blue gear to turn in."),
        (Verdict.Vendor, "Vendor", "Nothing to vendor."),
        (Verdict.Trash, "Trash", "No trash. Nice."),
        (Verdict.Keep, "Keep", "Nothing kept."),
        (Verdict.Unpriced, "Unpriced", "Everything is priced."),
    ];

    private readonly Plugin plugin;

    private string? message;

    public MainWindow(Plugin plugin)
        : base("Bag Advisor###BagAdvisorMain")
    {
        this.plugin = plugin;
        Size = new Vector2(780, 560);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => plugin.Advice.CheckPricesNow();

    public override void Draw()
    {
        if (!plugin.IsLoggedIn || plugin.SellWorld() is not { } world)
        {
            ImGui.TextWrapped("Log in to a character to see your bags.");
            return;
        }

        DrawPriceHeader(world.Name);
        ImGui.Separator();
        DrawActions();
        ImGui.Separator();
        DrawTotals();

        if (ImGui.BeginTabBar("verdicts"))
        {
            foreach (var (verdict, label, empty) in Tabs)
            {
                var rows = plugin.Advice.All.Where(a => a.Verdict == verdict).ToList();
                if (verdict == Verdict.Unpriced && rows.Count == 0) continue;
                if (ImGui.BeginTabItem($"{label} ({rows.Count})###{verdict}"))
                {
                    DrawTable(verdict, rows, empty);
                    ImGui.EndTabItem();
                }
            }
            ImGui.EndTabBar();
        }
    }

    private void DrawPriceHeader(string world)
    {
        var prices = plugin.Prices;
        ImGui.Text($"Prices on {world}");
        ImGui.SameLine();
        if (prices.IsFetching)
        {
            ImGui.TextDisabled(prices.Progress ?? "Fetching…");
        }
        else
        {
            if (prices.Snapshot is { } snap) ImGui.TextDisabled($"updated {Ago(snap.FetchedAt)}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Refresh prices")) plugin.Advice.RefreshPrices();
        }

        ImGui.SameLine(ImGui.GetWindowWidth() - 80);
        if (ImGui.SmallButton("Settings")) plugin.ToggleConfigUi();

        if (prices.LastError is { } err) ImGui.TextColored(Bad, $"Price fetch failed: {err}");
    }

    private void DrawActions()
    {
        var saddleOpen = plugin.IsSaddlebagOpen;

        ImGui.Text("Sort:");
        foreach (var (target, label) in ItemSort.Targets)
        {
            var isSaddle = target.Contains("saddlebag", StringComparison.Ordinal);
            var needsPremium = target == "rightsaddlebag";
            if (needsPremium && !plugin.Advice.PremiumLoaded) continue;

            ImGui.SameLine();
            using (DisabledIf(isSaddle && !saddleOpen))
            {
                if (ImGui.Button(label)) message = plugin.Sort(target) ?? $"Sorted {label.ToLowerInvariant()}.";
            }
            if (isSaddle && !saddleOpen) Tooltip("Open the saddlebag to sort it.");
            else Tooltip($"Runs the game's /itemsort with: {plugin.Configuration.SortConditionFor(target)}");
        }

        var stash = plugin.Stash;
        if (stash.IsRunning)
        {
            if (ImGui.Button("Stop stashing")) stash.Stop("Stopped.");
        }
        else
        {
            var pending = saddleOpen ? plugin.Advice.PendingStash : 0;
            using (DisabledIf(!saddleOpen || pending == 0))
            {
                if (ImGui.Button($"Stash into saddlebag ({pending})")) stash.Start();
            }
            Tooltip(saddleOpen
                ? "Moves inventory items into the saddlebag when it already holds the same item and quality."
                : "Open the saddlebag (from the Character menu, or near your chocobo) to stash.");
        }

        ImGui.SameLine();
        var auto = plugin.Configuration.AutoStashOnOpen;
        if (ImGui.Checkbox("Stash automatically when I open the saddlebag", ref auto))
        {
            plugin.Configuration.AutoStashOnOpen = auto;
            plugin.Configuration.Save();
        }

        if (stash.Status is { } status) ImGui.TextDisabled(status);
        if (message is { } m) ImGui.TextDisabled(m);
        if (!plugin.Advice.SaddlebagLoaded)
            ImGui.TextColored(Warn, "Saddlebag not loaded yet: open it once this session to include it.");
    }

    private void DrawTotals()
    {
        double Sum(Verdict v) => plugin.Advice.All.Where(a => a.Verdict == v).Sum(a => a.Gil);
        var seals = plugin.Advice.All.Where(a => a.Verdict == Verdict.GrandCompany).Sum(a => (double)a.Seals);
        var trash = plugin.Advice.All.Count(a => a.Verdict == Verdict.Trash);
        ImGui.Text($"Market board ~{Sum(Verdict.Sell):N0} gil   ·   Grand Company {seals:N0} seals   ·   " +
                   $"Vendor {Sum(Verdict.Vendor):N0} gil   ·   Trash {trash} item(s)");
    }

    private void DrawTable(Verdict verdict, IReadOnlyList<Advice> rows, string empty)
    {
        if (rows.Count == 0)
        {
            ImGui.TextDisabled(empty);
            return;
        }

        if (verdict == Verdict.GrandCompany)
            ImGui.TextDisabled("Turn in at your Grand Company's personnel officer → Expert Delivery.");
        if (verdict == Verdict.Trash)
            ImGui.TextDisabled("No market, vendor or seal value. Check before discarding: the plugin can't see quests or glamour plans.");

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH |
                                      ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable;
        if (!ImGui.BeginTable("rows", 6, flags)) return;

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthFixed, 90);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableSetupColumn(verdict == Verdict.GrandCompany ? "Seals" : "Value", ImGuiTableColumnFlags.WidthFixed, 110);
        ImGui.TableSetupColumn("Why", ImGuiTableColumnFlags.WidthFixed, 200);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableHeadersRow();

        var keep = plugin.Configuration.KeepItemIds;
        var i = 0;
        foreach (var a in rows)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);

            ImGui.TableNextColumn();
            var name = a.Stack.IsHq ? $"{a.Info.Name} (HQ)" : a.Info.Name;
            ImGui.Text(a.Stack.HasGlamour ? $"{name} (glamoured)" : name);
            Tooltip(a.Info.Category);

            ImGui.TableNextColumn();
            ImGui.Text(BagLabel(a.Stack.Bag));

            ImGui.TableNextColumn();
            ImGui.Text(a.Stack.Quantity.ToString());

            ImGui.TableNextColumn();
            switch (a.Verdict)
            {
                case Verdict.Sell:
                    ImGui.Text($"{a.Gil:N0}");
                    Tooltip($"{a.UnitPrice:N0} each, after 5% tax");
                    break;
                case Verdict.GrandCompany:
                    ImGui.Text($"{a.Seals:N0}");
                    break;
                case Verdict.Vendor:
                    ImGui.Text($"{a.Gil:N0}");
                    if (a.UnitPrice is { } p) Tooltip($"Market price {p:N0} each, below your listing threshold");
                    break;
                default:
                    ImGui.TextDisabled(a.UnitPrice is { } up ? $"({up:N0} ea)" : "-");
                    break;
            }

            ImGui.TableNextColumn();
            ImGui.TextDisabled(a.Reason);

            ImGui.TableNextColumn();
            var kept = keep.Contains(a.Info.ItemId);
            if (verdict != Verdict.Keep || kept)
            {
                if (ImGui.SmallButton(kept ? "Unkeep" : "Keep"))
                {
                    if (kept) keep.Remove(a.Info.ItemId);
                    else keep.Add(a.Info.ItemId);
                    plugin.Configuration.Save();
                    plugin.Advice.Invalidate();
                }
                Tooltip(kept ? "Remove from your keep list." : "Never suggest selling or discarding this item.");
            }

            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private static string BagLabel(Bag bag) => bag switch
    {
        Bag.Inventory => "Inventory",
        Bag.Armoury => "Armoury",
        Bag.Saddlebag => "Saddlebag",
        _ => "Saddlebag+",
    };

    private static Disabled DisabledIf(bool disabled) => new(disabled);

    /// <summary>Disables the widgets inside a using block.</summary>
    private readonly struct Disabled : IDisposable
    {
        private readonly bool active;

        public Disabled(bool disabled)
        {
            active = disabled;
            if (active) ImGui.BeginDisabled();
        }

        public void Dispose()
        {
            if (active) ImGui.EndDisabled();
        }
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip(text);
    }

    private static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.UtcNow - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m ago" : $"{(int)d.TotalHours}h ago";
    }
}
