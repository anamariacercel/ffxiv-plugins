using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using SupplyAdvisor.Core;

namespace SupplyAdvisor.Windows;

/// <remarks>
/// Built to work without a mouse (Steam Deck touch screen, trackpads, controller):
/// widths follow the font scale, buttons can be made larger, nothing needed is only
/// in a tooltip, and every right-click menu also opens from a visible arrow button.
/// </remarks>
public sealed class MainWindow : Window
{
    private static readonly Vector4 Good = new(0.5f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Warn = new(1f, 0.75f, 0.3f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.4f, 1f);

    private const ImGuiTableFlags TableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable;

    private readonly Plugin plugin;
    private int pushedStyles;

    public MainWindow(Plugin plugin)
        : base("Supply Advisor###SupplyAdvisorMain")
    {
        this.plugin = plugin;
        Size = new Vector2(820, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    private MissionService Missions => plugin.Missions;

    public override void OnOpen()
    {
        Missions.Planning = true;
        Missions.Refresh();
    }

    public override void OnClose() => Missions.Planning = false;

    public override void PreDraw()
    {
        pushedStyles = 0;
        if (!plugin.Configuration.LargeControls) return;
        var style = ImGui.GetStyle();
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(style.FramePadding.X * 1.5f, style.FramePadding.Y * 2f));
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(style.CellPadding.X * 1.5f, style.CellPadding.Y * 2.5f));
        ImGui.PushStyleVar(ImGuiStyleVar.SelectableTextAlign, new Vector2(0f, 0.5f));
        pushedStyles = 3;
    }

    public override void PostDraw()
    {
        if (pushedStyles > 0) ImGui.PopStyleVar(pushedStyles);
        pushedStyles = 0;
    }

    public override void Draw()
    {
        if (!Plugin.PlayerState.IsLoaded)
        {
            ImGui.TextWrapped("Log in to a character to plan your supply missions.");
            return;
        }

        DrawHeader();
        ImGui.Separator();
        DrawMissions();
        ImGui.Separator();
        DrawPlan();
    }

    private void DrawHeader()
    {
        var today = Missions.Today();
        var resetIn = MissionDay.NextReset(DateTimeOffset.UtcNow) - DateTimeOffset.UtcNow;
        ImGui.AlignTextToFramePadding();
        ImGui.Text("Today's missions");
        ImGui.SameLine();
        ImGui.TextDisabled(today is { Items.Count: > 0 }
            ? $"from the {today.Source}, {Ago(today.SeenAt)} · new missions in {resetIn.Hours}h {resetIn.Minutes:D2}m"
            : $"new missions in {resetIn.Hours}h {resetIn.Minutes:D2}m");

        ImGui.SameLine();
        var x = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(Math.Max(x, x + ImGui.GetContentRegionAvail().X - ActionWidth("Settings")));
        if (ActionButton("Settings")) plugin.ToggleConfigUi();

        if (!Missions.SaddlebagLoaded)
            WrappedColored(Warn, "Saddlebag not loaded yet: open it once this session so its items count.");
    }

    private void DrawMissions()
    {
        var today = Missions.Today();
        var levels = Missions.Levels;
        var known = today?.Items.ToDictionary(m => m.JobId) ?? [];

        if (known.Count == 0)
        {
            ImGui.TextColored(Warn, "Today's missions haven't been seen yet.");
            ImGui.TextWrapped("Open Timers (Duty menu → Timers) and select Grand Company Supply & Provisioning Missions, " +
                              "or talk to your Grand Company's Personnel Officer. The plugin reads the list from either window " +
                              "and remembers it until the next reset.");
            var all = plugin.Configuration.PlanAllCandidates;
            if (ImGui.Checkbox("Until then, plan for every item each job could be asked for", ref all))
            {
                plugin.Configuration.PlanAllCandidates = all;
                plugin.Configuration.Save();
                Missions.Refresh();
            }
        }

        // Rows hold checkboxes, so they're at least a frame tall. Leave the plan below at least half the space.
        var rowHeight = ImGui.GetFrameHeight() + ImGui.GetStyle().CellPadding.Y * 2;
        var height = Math.Min(rowHeight * (levels.Count + 1) + Scaled(4), Math.Max(ImGui.GetContentRegionAvail().Y * 0.45f, rowHeight * 4));
        if (!ImGui.BeginTable("missions", 7, TableFlags, new Vector2(0, height))) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, Scaled(35));
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, Scaled(40));
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, Scaled(125));
        ImGui.TableSetupColumn("Plan", ImGuiTableColumnFlags.WidthFixed, CheckboxWidth("Plan"));
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, CheckboxWidth("Done"));
        ImGui.TableHeadersRow();

        var config = plugin.Configuration;
        foreach (var jobId in Jobs.DisplayOrder)
        {
            if (!levels.TryGetValue(jobId, out var level)) continue;
            ImGui.TableNextRow();
            ImGui.PushID((int)jobId);

            Cell();
            ImGui.Text($"{Jobs.Abbrev(jobId)} {level}");

            var skipped = config.SkippedJobs.Contains(jobId);
            var done = today?.Done.Contains(jobId) ?? false;

            if (known.TryGetValue(jobId, out var mission))
            {
                var have = Missions.Holdings.GetValueOrDefault(mission.ItemId);
                Cell();
                ImGui.TextWrapped(plugin.Facts.NameOf(mission.ItemId) ?? $"Item #{mission.ItemId}");
                Cell();
                ImGui.Text(mission.Quantity.ToString());
                Cell();
                ImGui.Text(have.ToString());
                Cell();
                if (done) ImGui.TextDisabled("Turned in");
                else if (skipped) ImGui.TextDisabled("Skipped");
                else if (have >= mission.Quantity) ImGui.TextColored(Good, "Ready to turn in");
                else ImGui.Text(Jobs.IsCrafter(jobId) ? $"Craft {mission.Quantity - have}" : $"Gather {mission.Quantity - have}");
            }
            else
            {
                var candidates = plugin.Facts.Duties.CandidatesFor(jobId, level)?.Items ?? [];
                Cell();
                if (candidates.Count == 0)
                    ImGui.TextDisabled("No mission at this level");
                else
                    DimWrapped("One of: " + string.Join(", ", candidates.Select(c => plugin.Facts.NameOf(c.ItemId))));
                Cell();
                Cell();
                Cell();
                ImGui.TextDisabled(known.Count == 0 ? "Not seen yet" : "Not in the list");
            }

            Cell();
            var plan = !skipped;
            if (ImGui.Checkbox("##plan", ref plan))
            {
                if (plan) config.SkippedJobs.Remove(jobId);
                else config.SkippedJobs.Add(jobId);
                config.Save();
                Missions.Refresh();
            }
            Tooltip(plan ? "Planned. Untick to leave this job out (kept for next time)." : "Not planned. Tick to include this job.");

            Cell();
            if (ImGui.Checkbox("##done", ref done)) Missions.SetDone(jobId, done);
            Tooltip("Tick once turned in today, so it leaves the plan. Clears at the daily reset.");

            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawPlan()
    {
        var plan = Missions.Plan;
        if (Missions.Planned.Count == 0)
        {
            ImGui.TextDisabled("Nothing to plan.");
            return;
        }

        var blocked = plan.Gather.Count(g => !g.CanGather) + plan.Crystals.Count(g => !g.CanGather);
        var crafts = plan.Crafts.Count(c => c.LevelTooLow);
        if (plan.Gather.Count == 0 && plan.Crystals.Count == 0 && plan.Other.Count == 0)
            WrappedColored(Good, "Your bags already hold everything these missions need.");
        else
            ImGui.TextWrapped($"{plan.Gather.Count} item(s) to gather, {plan.Crystals.Count} crystal type(s), {plan.Other.Count} to buy or find elsewhere.");
        if (blocked > 0)
            WrappedColored(Bad, $"{blocked} item(s) you can't gather yet: level too low or zone not unlocked (red rows).");
        if (crafts > 0)
            WrappedColored(Warn, $"{crafts} craft(s) above your crafter level (see Crafts).");

        if (!ImGui.BeginTabBar("plan")) return;
        if (ImGui.BeginTabItem($"Gather ({plan.Gather.Count})###gather"))
        {
            DrawGather(plan.Gather, "Nothing to gather: your bags cover it.");
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem($"Crystals ({plan.Crystals.Count})###crystals"))
        {
            DrawGather(plan.Crystals, "Enough crystals in your bags.");
            ImGui.EndTabItem();
        }
        if (plan.Other.Count > 0 && ImGui.BeginTabItem($"Buy / other ({plan.Other.Count})###other"))
        {
            DrawOther(plan.Other);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem($"Crafts ({plan.Crafts.Count})###crafts"))
        {
            DrawCrafts(plan.Crafts);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem($"From your bags ({plan.Covered.Count})###bags"))
        {
            DrawCovered(plan.Covered);
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawGather(IReadOnlyList<GatherLine> lines, string empty)
    {
        if (lines.Count == 0)
        {
            ImGui.TextDisabled(empty);
            return;
        }

        var goButton = plugin.HasGatherBuddy;
        var buyButton = lines.Any(l => l.AlsoSoldByVendor);
        var baitButton = lines.Any(l => l.Spot.JobId == Jobs.Fisher);
        DrawTravelStatus(buyButton || baitButton);
        if (!ImGui.BeginTable("gather", 5 + (goButton ? 1 : 0) + (buyButton ? 1 : 0) + (baitButton ? 1 : 0), TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, Scaled(40));
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthFixed, Scaled(170));
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch);
        if (goButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Go"));
        if (buyButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Buy", arrow: true));
        if (baitButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Bait", arrow: true));
        ImGui.TableHeadersRow();

        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            var spot = line.Spot;
            var vendors = line.AlsoSoldByVendor ? VendorsFor(line.ItemId) : null;
            var bait = spot.JobId == Jobs.Fisher ? BaitFor(line.ItemId, spot.TerritoryId) : null;

            Cell();
            if (line.CanGather) ImGui.TextWrapped(line.Name);
            else WrappedColored(Bad, line.Name);

            Cell();
            ImGui.Text(line.Needed.ToString());

            Cell();
            var levelBad = line.Issues.HasFlag(GatherIssue.LevelTooLow) || line.Issues.HasFlag(GatherIssue.JobLocked);
            var jobText = $"{Jobs.Abbrev(spot.JobId)} {spot.Level}";
            if (levelBad) ImGui.TextColored(Bad, jobText);
            else ImGui.Text(jobText);
            Tooltip(line.YourLevel > 0 ? $"Your {Jobs.Abbrev(spot.JobId)} is level {line.YourLevel}." : $"You haven't unlocked {Jobs.Abbrev(spot.JobId)}.");

            Cell();
            var zone = spot.Zone.Length > 0 ? spot.Zone : "?";
            if (line.Issues.HasFlag(GatherIssue.ZoneLocked)) WrappedColored(Bad, zone);
            else ImGui.TextWrapped(zone);

            Cell();
            var notes = Notes(line).ToList();
            if (vendors != null) notes.Add(VendorNote(vendors));
            if (notes.Count > 0) DimWrapped(string.Join(" · ", notes));
            if (bait?.Text is { } baitText) WrappedColored(Warn, baitText);
            if (bait?.Note is { } baitNote) DimWrapped(baitNote);
            if (line.OtherSpots.Count > 0)
                DimWrapped("Also: " + string.Join("; ", line.OtherSpots
                    .Select(s => $"{Jobs.Abbrev(s.JobId)} {s.Level} · {(s.Zone.Length > 0 ? s.Zone : "?")}{(s.IsTimed ? " (timed)" : "")}")
                    .Distinct()));

            if (goButton)
            {
                Cell();
                if (ActionButton("Go")) plugin.TryGatherBuddy(line.Name, spot.JobId);
                Tooltip("Find it with GatherBuddy.");
            }

            if (buyButton)
            {
                Cell();
                if (vendors != null) DrawBuyButton(line.ItemId, line.Name, vendors);
            }

            if (baitButton)
            {
                Cell();
                if (bait?.Answer is { } answer)
                {
                    ImGui.PushID("bait");
                    DrawBuyButton(answer.Shop.ItemId, answer.Shop.Name, VendorsFor(answer.Shop.ItemId), "Bait");
                    ImGui.PopID();
                }
            }

            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    /// <summary>What to fish an item with, for the Gather tab: the line to show, a note, and the bait to buy.</summary>
    private sealed record BaitInfo(string? Text, string? Note, ItemLocator.BaitAnswer? Answer);

    private BaitInfo BaitFor(uint fishId, uint territoryId)
    {
        var answer = plugin.Locator.Bait(fishId, territoryId == 0 ? null : territoryId, out var loading);
        if (loading) return new(null, "Bait: looking up...", null);
        if (answer == null)
        {
            var error = plugin.Sources.Get(fishId).Error;
            return new(null, error != null ? $"Bait unknown ({error})" : null, null);
        }
        var others = answer.Others.Count > 0
            ? $"Some holes use {string.Join(" or ", answer.Others.Take(2).Select(o => o.Describe()))}"
            : null;
        return new($"Bait: {answer.Bait.Describe()}", others, answer);
    }

    private static IEnumerable<string> Notes(GatherLine line)
    {
        var spot = line.Spot;
        var job = Jobs.Abbrev(spot.JobId);
        if (line.Issues.HasFlag(GatherIssue.JobLocked)) yield return $"{job} not unlocked";
        if (line.Issues.HasFlag(GatherIssue.LevelTooLow)) yield return $"Needs {job} {spot.Level}, you're {line.YourLevel}";
        if (line.Issues.HasFlag(GatherIssue.ZoneLocked)) yield return "Zone not unlocked yet (no aetheryte attuned)";
        if (line.Issues.HasFlag(GatherIssue.Timed)) yield return spot.Zone == "Ocean fishing" ? "Ocean fishing only" : "Timed node";
        if (line.Issues.HasFlag(GatherIssue.Hidden)) yield return "Hidden: needs a reveal";
        if (line.Issues.HasFlag(GatherIssue.Starred)) yield return $"{spot.Stars}★: needs gathering stats";
    }

    private void DrawOther(IReadOnlyList<OtherLine> lines)
    {
        DimWrapped("Not gatherable or craftable: buy it, or get it from monsters, retainers or the market board. " +
                   "Go teleports to the nearest attuned aetheryte and flags the vendor or where the monsters are; " +
                   "the arrow next to it lists other vendors and monsters. Monster spots are their biggest camp from players' sightings " +
                   "(Teamcraft); ~ marks only the Hunting Log's area.");
        if (plugin.Sightings.Error is { } sightingError)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Warn, sightingError);
            ImGui.SameLine();
            if (ActionButton("Retry##sightings")) plugin.Sightings.Retry();
        }
        else if (plugin.Sightings.Loading)
        {
            ImGui.TextDisabled("Downloading monster spawn data (once a week)...");
        }
        var travel = plugin.Travel;
        if (travel.Status is { } status) WrappedColored(travel.Succeeded ? Good : Warn, status);

        if (!ImGui.BeginTable("other", 4, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, Scaled(40));
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Go", arrow: true));
        ImGui.TableHeadersRow();
        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            Cell();
            ImGui.TextWrapped(line.Name);
            Cell();
            ImGui.Text(line.Needed.ToString());

            Cell();
            var lookup = plugin.Sources.Get(line.ItemId);
            var destinations = lookup.Sources is { } sources ? travel.Destinations(sources) : [];
            var best = destinations.FirstOrDefault();
            if (lookup.Loading)
            {
                DimWrapped(line.SoldByVendor ? "Sold by NPC vendors · looking up where..." : "Looking up where...");
            }
            else if (lookup.Error is { } error)
            {
                WrappedColored(Warn, line.SoldByVendor ? $"Sold by NPC vendors ({error})" : $"Drop or other source ({error})");
                if (ActionButton("Retry")) plugin.Sources.Retry(line.ItemId);
            }
            else if (best == null)
            {
                if (line.SoldByVendor) ImGui.TextWrapped("Sold by NPC vendors");
                else WrappedColored(Warn, "No vendor or monster known: market board, retainers or other");
            }
            else
            {
                var text = $"{(best.IsVendor ? "Buy from" : "Drops from")} {best.Who} · {best.Zone}{best.Coords}";
                if (best.CanGo) ImGui.TextWrapped(text);
                else WrappedColored(Warn, text);
                Tooltip(string.Join("\n", destinations.Take(15).Select(Describe)) +
                        (destinations.Count > 15 ? $"\n...and {destinations.Count - 15} more" : ""));
                if (!best.CanGo && best.Problem != null) DimWrapped($"Can't go: {best.Problem}");
                if (best.Note != null) DimWrapped(best.Note);
                if (destinations.Count > 1) DimWrapped($"+{destinations.Count - 1} other place(s): use the arrow.");
            }

            Cell();
            if (best != null)
            {
                if (!best.CanGo) ImGui.BeginDisabled();
                if (ActionButton("Go")) travel.Go(line.Name, best);
                if (!best.CanGo) ImGui.EndDisabled();
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("sources");
                Tooltip(best.CanGo
                    ? $"Teleport for {best.Who} in {best.Zone}{(best.Coords.Length > 0 ? " and flag the spot" : "")}."
                    : $"Nowhere you can teleport to: {best.Problem}.");
                if (destinations.Count > 1)
                {
                    ImGui.SameLine();
                    if (MoreButton()) ImGui.OpenPopup("sources");
                    Tooltip("Other vendors and monsters.");
                }
                if (ImGui.BeginPopup("sources"))
                {
                    DrawSourceMenu(line.Name, destinations);
                    ImGui.EndPopup();
                }
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    /// <summary>
    /// Whether the bags hold this row's ingredients now: "Ready to craft",
    /// "Can craft 2 of 5 now" or what's missing, with the shortfall on the next line.
    /// </summary>
    private void DrawReadiness(CraftLine line)
    {
        var recipe = plugin.Facts.Get(line.ItemId)?.Recipes.FirstOrDefault(r => r.RecipeId == line.RecipeId);
        if (recipe == null) return;
        var holdings = Missions.Holdings;
        var r = CraftReadiness.For(recipe, line.Crafts, id => holdings.GetValueOrDefault(id));

        if (r.Ready)
        {
            if (line.LevelTooLow) ImGui.TextColored(Warn, "Ingredients ready");
            else ImGui.TextColored(Good, "Ready to craft");
            Tooltip(line.LevelTooLow
                ? "Your bags hold everything for these crafts, but your level is too low for the recipe."
                : $"Your bags hold everything for all {line.Crafts} craft(s).");
            return;
        }

        if (r.CanCraft > 0) ImGui.TextColored(Warn, $"Can craft {r.CanCraft} of {r.Crafts} now");
        else ImGui.TextDisabled("Missing ingredients");
        Tooltip("Counts what's in your bags now; rows that share an ingredient are each checked on their own.");
        DimWrapped("Still need " + string.Join(", ", r.Missing
            .Select(m => $"{m.Amount} {plugin.Facts.NameOf(m.ItemId) ?? $"Item #{m.ItemId}"}")));
    }

    /// <summary>The last teleport's result, on tabs that have Buy or Go buttons.</summary>
    private void DrawTravelStatus(bool show)
    {
        if (show && plugin.Travel.Status is { } status)
            WrappedColored(plugin.Travel.Succeeded ? Good : Warn, status);
    }

    /// <summary>Which NPCs sell an item, once looked up.</summary>
    private sealed record VendorInfo(bool Loading, string? Error, List<Destination> Vendors)
    {
        public Destination? Best => Vendors.FirstOrDefault();
    }

    private VendorInfo VendorsFor(uint itemId)
    {
        var lookup = plugin.Sources.Get(itemId);
        if (lookup.Error is { } error) return new(false, error, []);
        if (lookup.Sources is not { } sources) return new(true, null, []);
        return new(false, null, plugin.Travel.Destinations(sources).Where(d => d.IsVendor).ToList());
    }

    /// <summary>The Notes text for an item NPCs also sell: where Buy would take you, or why it can't.</summary>
    private static string VendorNote(VendorInfo v) => v switch
    {
        { Loading: true } => "Also sold by vendors (looking up where...)",
        { Error: { } e } => $"Also sold by vendors ({e})",
        { Best: null } => "Also sold by vendors (location unknown)",
        { Best: { CanGo: false } b } => $"Also sold by vendors, none you can teleport to ({b.Problem})",
        _ => $"Also sold by {v.Best!.Who} · {v.Best.Zone}{v.Best.Coords}",
    };

    /// <summary>
    /// Buy, for an item NPCs also sell: teleports to the aetheryte nearest
    /// the best vendor you can reach and flags the vendor. The arrow (or a
    /// right-click) lists the other vendors.
    /// </summary>
    private void DrawBuyButton(uint itemId, string itemName, VendorInfo v, string label = "Buy")
    {
        if (v.Loading)
        {
            ImGui.BeginDisabled();
            ActionButton(label);
            ImGui.EndDisabled();
            Tooltip("Looking up which vendors sell it...");
            return;
        }
        if (v.Error is { } error)
        {
            if (ActionButton(label)) plugin.Sources.Retry(itemId);
            Tooltip($"{error}. Select to try again.");
            return;
        }

        var vendors = v.Vendors;
        var best = v.Best;
        if (best is not { CanGo: true })
        {
            ImGui.BeginDisabled();
            ActionButton(label);
            ImGui.EndDisabled();
            Tooltip(best == null
                ? $"{itemName} is sold by NPCs, but no vendor's location is known."
                : "No vendor you can teleport to:\n" + string.Join("\n", vendors.Take(15).Select(Describe)));
            return;
        }

        if (ActionButton(label)) plugin.Travel.Go(itemName, best);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("vendors");
        Tooltip($"{(label == "Buy" ? "" : $"{itemName}: ")}Teleport for {best.Who}{(best.What.Length > 0 ? $" ({best.What})" : "")} in {best.Zone}{best.Coords}" +
                $"{(best.HasSpot ? " and flag them" : "")}.");
        if (vendors.Count > 1)
        {
            ImGui.SameLine();
            if (MoreButton()) ImGui.OpenPopup("vendors");
            Tooltip($"The other {vendors.Count - 1} vendor(s).");
        }
        if (ImGui.BeginPopup("vendors"))
        {
            DrawSourceMenu(itemName, vendors);
            ImGui.EndPopup();
        }
    }

    private void DrawSourceMenu(string itemName, List<Destination> destinations)
    {
        var vendor = true;
        var first = true;
        var j = 0;
        var rowSize = new Vector2(0, plugin.Configuration.LargeControls ? ImGui.GetFrameHeight() : 0);
        foreach (var d in destinations.OrderBy(d => d.IsVendor ? 0 : 1))
        {
            if (first || d.IsVendor != vendor)
            {
                if (!first) ImGui.Separator();
                ImGui.TextDisabled(d.IsVendor ? "Vendors" : "Monsters");
                vendor = d.IsVendor;
                first = false;
            }
            ImGui.PushID(j++);
            var label = $"{d.Who}{(d.What.Length > 0 ? $" ({d.What})" : "")} · {d.Zone}{d.Coords}";
            if (!d.CanGo && d.Problem != null) label += $" — {d.Problem}";
            if (ImGui.Selectable(label, false, d.CanGo ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled, rowSize))
                plugin.Travel.Go(itemName, d);
            ImGui.PopID();
        }
    }

    private static string Describe(Destination d) =>
        $"{(d.IsVendor ? "Vendor" : "Monster")}: {d.Who}{(d.What.Length > 0 ? $" ({d.What})" : "")} · {d.Zone}{d.Coords}" +
        (d.Note != null ? $" [{d.Note}]" : "") +
        (d.Problem != null ? $" — {d.Problem}" : "");

    private void DrawCrafts(IReadOnlyList<CraftLine> lines)
    {
        if (lines.Count == 0)
        {
            ImGui.TextDisabled("Nothing to craft.");
            return;
        }
        DimWrapped("In order: make lower steps first, they feed the later ones. " +
                   "Craft switches to that job's gearset and opens the recipe. " +
                   "Buy, on items NPCs sell, teleports to a vendor and flags them; the arrow lists the other vendors.");
        var launcher = plugin.Launcher;
        if (launcher.Status is { } status) WrappedColored(launcher.Succeeded ? Good : Warn, status);
        var buyButton = lines.Any(l => l.AlsoSoldByVendor);
        DrawTravelStatus(buyButton);

        if (!ImGui.BeginTable("crafts", buyButton ? 8 : 7, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Step", ImGuiTableColumnFlags.WidthFixed, Scaled(35));
        ImGui.TableSetupColumn("Craft", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
        ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthFixed, Scaled(45));
        ImGui.TableSetupColumn("Makes", ImGuiTableColumnFlags.WidthFixed, Scaled(45));
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch);
        if (buyButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Buy", arrow: true));
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ActionWidth("Craft"));
        ImGui.TableHeadersRow();
        var currentJob = CraftLauncher.CurrentJob;
        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            var vendors = line.AlsoSoldByVendor ? VendorsFor(line.ItemId) : null;
            Cell();
            ImGui.Text(line.Step.ToString());
            Cell();
            ImGui.TextWrapped(line.Name);
            Cell();
            var job = $"{Jobs.Abbrev(line.JobId)} {line.RecipeLevel}";
            if (line.LevelTooLow) ImGui.TextColored(Bad, job);
            else ImGui.Text(job);
            Cell();
            ImGui.Text(line.Crafts.ToString());
            Cell();
            ImGui.Text(line.Makes.ToString());
            Cell();
            DrawReadiness(line);
            var notes = new List<string>();
            if (line.LevelTooLow)
                notes.Add(line.YourLevel > 0 ? $"Your {Jobs.Abbrev(line.JobId)} is {line.YourLevel}" : $"{Jobs.Abbrev(line.JobId)} not unlocked");
            if (vendors != null) notes.Add(VendorNote(vendors));
            if (notes.Count > 0) DimWrapped(string.Join(" · ", notes));

            if (buyButton)
            {
                Cell();
                if (vendors != null) DrawBuyButton(line.ItemId, line.Name, vendors);
            }

            Cell();
            if (launcher.IsBusy) ImGui.BeginDisabled();
            if (ActionButton("Craft")) launcher.Start(line);
            if (launcher.IsBusy) ImGui.EndDisabled();
            Tooltip(currentJob == line.JobId
                ? "Open this recipe in the crafting log."
                : $"Switch to your {Jobs.Abbrev(line.JobId)} gearset and open this recipe in the crafting log.");

            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private static void DrawCovered(IReadOnlyList<CoveredLine> lines)
    {
        if (lines.Count == 0)
        {
            ImGui.TextDisabled("Nothing taken from your bags.");
            return;
        }
        DimWrapped("Already in your inventory, crystal bag, saddlebag or armoury chest, so left off the lists.");
        if (!ImGui.BeginTable("covered", 3, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Using", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableSetupColumn("Held", ImGuiTableColumnFlags.WidthFixed, Scaled(50));
        ImGui.TableHeadersRow();
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextWrapped(line.Name);
            ImGui.TableNextColumn();
            ImGui.Text(line.Used.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(line.Held.ToString());
        }
        ImGui.EndTable();
    }

    // --- Sizing and controls -------------------------------------------------

    /// <summary>A width in unscaled pixels, grown with Dalamud's font scale.</summary>
    private static float Scaled(float px) => px * ImGuiHelpers.GlobalScale;

    /// <summary>Narrowest button, so short labels like "Go" are still easy to hit.</summary>
    private float MinButtonWidth => plugin.Configuration.LargeControls ? Scaled(52) : 0;

    private float ButtonWidth(string label)
    {
        var visible = label.Split("##")[0];
        return Math.Max(ImGui.CalcTextSize(visible).X + ImGui.GetStyle().FramePadding.X * 2, MinButtonWidth);
    }

    /// <summary>Width of a button column: the button, plus the arrow beside it when there can be one.</summary>
    private float ActionWidth(string label, bool arrow = false) =>
        ButtonWidth(label) + (arrow ? ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight() : 0);

    private bool ActionButton(string label) => ImGui.Button(label, new Vector2(ButtonWidth(label), 0));

    /// <summary>Opens a row's list of other places: the touch- and controller-friendly right-click.</summary>
    private static bool MoreButton() => ImGui.ArrowButton("##more", ImGuiDir.Down);

    private static float CheckboxWidth(string header) => Math.Max(ImGui.CalcTextSize(header).X, ImGui.GetFrameHeight());

    /// <summary>Next table cell, with text lined up with the buttons and checkboxes in the row.</summary>
    private static void Cell()
    {
        ImGui.TableNextColumn();
        ImGui.AlignTextToFramePadding();
    }

    private static void DimWrapped(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    private static void WrappedColored(Vector4 color, string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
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
