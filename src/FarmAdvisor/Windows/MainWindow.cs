using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FarmAdvisor.Core;

namespace FarmAdvisor.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Warn = new(1f, 0.75f, 0.3f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.4f, 1f);

    private readonly Plugin plugin;

    // Ranking is cached and only recomputed when one of its inputs changes.
    private MarketService.PriceSnapshot? rankedSnapshot;
    private string rankedLevels = string.Empty;
    private RankOptions? rankedOptions;
    private IReadOnlyList<FarmRow> ranked = [];

    public MainWindow(Plugin plugin)
        : base("Farm Advisor###FarmAdvisorMain")
    {
        this.plugin = plugin;
        Size = new Vector2(760, 520);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => RefreshIfStale();

    public override void Draw()
    {
        var levels = plugin.ReadLevels();
        var world = plugin.SellWorld();

        if (levels.Count == 0 || world is null)
        {
            ImGui.TextWrapped("Log in to a character to see suggestions.");
            return;
        }

        DrawHeader(levels, world.Value.Name);
        ImGui.Separator();

        var market = plugin.Market;
        if (market.LastError is { } err) ImGui.TextColored(Bad, $"Price fetch failed: {err}");
        if (market.Snapshot is null)
        {
            ImGui.TextDisabled(market.IsFetching ? "Fetching prices from Universalis…" : "No prices yet. Press Refresh.");
            return;
        }

        var rows = Rank(levels, market.Snapshot);

        if (ImGui.BeginTabBar("jobs"))
        {
            DrawJobTab("All", rows);
            foreach (var job in Enum.GetValues<GatherJob>())
                DrawJobTab(JobLabel(job, levels), rows.Where(r => r.Item.Job == job).ToList());
            ImGui.EndTabBar();
        }
    }

    private void DrawHeader(Dictionary<GatherJob, int> levels, string world)
    {
        ImGui.Text($"Selling on {world}");
        ImGui.SameLine();
        ImGui.TextDisabled($"  MIN {Lv(GatherJob.Miner)}  BTN {Lv(GatherJob.Botanist)}  FSH {Lv(GatherJob.Fisher)}");

        var market = plugin.Market;
        ImGui.SameLine(ImGui.GetWindowWidth() - 240);
        if (market.IsFetching)
        {
            ImGui.TextDisabled(market.Progress ?? "Fetching…");
        }
        else
        {
            if (ImGui.Button("Refresh")) Refresh();
            if (market.Snapshot is { } snap)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"updated {Ago(snap.FetchedAt)}");
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Settings")) plugin.ToggleConfigUi();

        string Lv(GatherJob j) => levels.TryGetValue(j, out var l) ? l.ToString() : "-";
    }

    private void DrawJobTab(string label, IReadOnlyList<FarmRow> rows)
    {
        if (!ImGui.BeginTabItem(label)) return;

        if (rows.Count == 0)
        {
            ImGui.TextDisabled("Nothing at your level clears the filters. Try lowering 'Min sold/day' in Settings.");
            ImGui.EndTabItem();
            return;
        }

        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH |
                                      ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable;
        if (ImGui.BeginTable("rows", 7, flags))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 40);
            ImGui.TableSetupColumn("Lv", ImGuiTableColumnFlags.WidthFixed, 30);
            ImGui.TableSetupColumn("Price", ImGuiTableColumnFlags.WidthFixed, 80);
            ImGui.TableSetupColumn("Sold/day", ImGuiTableColumnFlags.WidthFixed, 70);
            ImGui.TableSetupColumn("Gil/day", ImGuiTableColumnFlags.WidthFixed, 90);
            ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableHeadersRow();

            foreach (var row in rows.Take(plugin.Configuration.MaxRows))
                DrawRow(row);

            ImGui.EndTable();
        }
        ImGui.EndTabItem();
    }

    private void DrawRow(FarmRow row)
    {
        var item = row.Item;
        ImGui.TableNextRow();

        ImGui.TableNextColumn();
        ImGui.Text(item.Name);
        if (item.IsTimedNode) Tag("timed", "Only on unspoiled, legendary or ephemeral nodes, or caught on ocean fishing.");
        if (item.IsHidden) Tag("hidden", "Hidden item: has to be revealed at the node.");
        if (item.Stars > 0) Tag(new string('*', item.Stars), "Starred: also needs Gathering/Perception stats.");

        ImGui.TableNextColumn();
        ImGui.Text(item.Job switch { GatherJob.Miner => "MIN", GatherJob.Botanist => "BTN", _ => "FSH" });

        ImGui.TableNextColumn();
        ImGui.Text(item.Level.ToString());

        ImGui.TableNextColumn();
        var price = Gil(row.UnitPrice);
        switch (row.PriceSource)
        {
            case PriceSource.LiveListing:
                ImGui.Text(price);
                break;
            case PriceSource.AverageBaitGuard:
                ImGui.TextColored(Warn, price);
                Tooltip($"Cheapest listing is {Gil(row.LiveListing ?? 0)}, over 5x the average sale. Treated as bait; using the average.");
                break;
            case PriceSource.AverageNoListings:
                ImGui.TextColored(Warn, price);
                Tooltip("Nothing listed right now: average sale price shown. You'd be the only seller.");
                break;
        }

        ImGui.TableNextColumn();
        ImGui.Text(row.DailySaleVelocity.ToString(row.DailySaleVelocity < 10 ? "0.0" : "N0"));

        ImGui.TableNextColumn();
        ImGui.Text(Gil(row.GilPerDay));
        if (row.SellableUnitsPerDay < row.DailySaleVelocity)
            Tooltip($"Counts {row.SellableUnitsPerDay:N0} of {row.DailySaleVelocity:N0} daily sales (your 'max units' setting).");

        ImGui.TableNextColumn();
        if (plugin.HasGatherBuddy)
        {
            ImGui.PushID((int)item.ItemId * 4 + (int)item.Job);
            if (ImGui.SmallButton("Go")) plugin.TryGatherBuddy(item);
            Tooltip("Find this node with GatherBuddy.");
            ImGui.PopID();
        }
    }

    private IReadOnlyList<FarmRow> Rank(Dictionary<GatherJob, int> levels, MarketService.PriceSnapshot snapshot)
    {
        var options = plugin.Configuration.ToRankOptions();
        var levelKey = string.Join(',', levels.OrderBy(kv => kv.Key).Select(kv => kv.Value));
        if (ReferenceEquals(snapshot, rankedSnapshot) && levelKey == rankedLevels && options == rankedOptions)
            return ranked;

        ranked = FarmRanker.Rank(plugin.Catalog, levels, snapshot.Stats, options);
        rankedSnapshot = snapshot;
        rankedLevels = levelKey;
        rankedOptions = options;
        return ranked;
    }

    private void RefreshIfStale()
    {
        if (plugin.SellWorld() is not { } world) return;
        if (plugin.Market.IsFetching) return;
        if (plugin.Market.IsStale(world.Name, TimeSpan.FromMinutes(plugin.Configuration.CacheMinutes)))
            Refresh();
    }

    private void Refresh()
    {
        if (plugin.SellWorld() is not { } world) return;
        var levels = plugin.ReadLevels();
        // Price everything you can reach by level, ignoring node-type toggles,
        // so flipping a setting doesn't need a refetch.
        var reach = new RankOptions { IncludeTimedNodes = true, IncludeHiddenItems = true, IncludeStarred = true };
        var ids = plugin.Catalog
            .Where(i => FarmRanker.IsEligible(i, levels, reach))
            .Select(i => i.ItemId)
            .Distinct()
            .ToList();
        plugin.Market.Refresh(world.Name, world.Id, ids);
    }

    private static string JobLabel(GatherJob job, Dictionary<GatherJob, int> levels)
    {
        var name = job switch { GatherJob.Miner => "Miner", GatherJob.Botanist => "Botanist", _ => "Fisher" };
        return levels.TryGetValue(job, out var lv) ? $"{name} {lv}" : name;
    }

    private static void Tag(string text, string tooltip)
    {
        ImGui.SameLine();
        ImGui.TextColored(Warn, $"[{text}]");
        Tooltip(tooltip);
    }

    private static void Tooltip(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }

    private static string Gil(double gil) => $"{gil:N0}";

    private static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.UtcNow - t;
        return d.TotalMinutes < 1 ? "just now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m ago" : $"{(int)d.TotalHours}h ago";
    }
}
