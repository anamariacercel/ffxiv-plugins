using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using SupplyAdvisor.Core;

namespace SupplyAdvisor.Windows;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Good = new(0.5f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Warn = new(1f, 0.75f, 0.3f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.4f, 1f);

    private const ImGuiTableFlags TableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable;

    private readonly Plugin plugin;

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
        ImGui.Text("Today's missions");
        ImGui.SameLine();
        ImGui.TextDisabled(today is { Items.Count: > 0 }
            ? $"from the {today.Source}, {Ago(today.SeenAt)} · new missions in {resetIn.Hours}h {resetIn.Minutes:D2}m"
            : $"new missions in {resetIn.Hours}h {resetIn.Minutes:D2}m");

        ImGui.SameLine(ImGui.GetWindowWidth() - 80);
        if (ImGui.SmallButton("Settings")) plugin.ToggleConfigUi();

        if (!Missions.SaddlebagLoaded)
            ImGui.TextColored(Warn, "Saddlebag not loaded yet: open it once this session so its items count.");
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

        var height = Math.Min(ImGui.GetTextLineHeightWithSpacing() * (levels.Count + 1.6f), 300);
        if (!ImGui.BeginTable("missions", 7, TableFlags, new Vector2(0, height))) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 60);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Qty", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 120);
        ImGui.TableSetupColumn("Plan", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableHeadersRow();

        var config = plugin.Configuration;
        foreach (var jobId in Jobs.DisplayOrder)
        {
            if (!levels.TryGetValue(jobId, out var level)) continue;
            ImGui.TableNextRow();
            ImGui.PushID((int)jobId);

            ImGui.TableNextColumn();
            ImGui.Text($"{Jobs.Abbrev(jobId)} {level}");

            var skipped = config.SkippedJobs.Contains(jobId);
            var done = today?.Done.Contains(jobId) ?? false;

            if (known.TryGetValue(jobId, out var mission))
            {
                var have = Missions.Holdings.GetValueOrDefault(mission.ItemId);
                ImGui.TableNextColumn();
                ImGui.Text(plugin.Facts.NameOf(mission.ItemId) ?? $"Item #{mission.ItemId}");
                ImGui.TableNextColumn();
                ImGui.Text(mission.Quantity.ToString());
                ImGui.TableNextColumn();
                ImGui.Text(have.ToString());
                ImGui.TableNextColumn();
                if (done) ImGui.TextDisabled("Turned in");
                else if (skipped) ImGui.TextDisabled("Skipped");
                else if (have >= mission.Quantity) ImGui.TextColored(Good, "Ready to turn in");
                else ImGui.Text(Jobs.IsCrafter(jobId) ? $"Craft {mission.Quantity - have}" : $"Gather {mission.Quantity - have}");
            }
            else
            {
                var candidates = plugin.Facts.Duties.CandidatesFor(jobId, level)?.Items ?? [];
                ImGui.TableNextColumn();
                if (candidates.Count == 0)
                    ImGui.TextDisabled("No mission at this level");
                else
                    ImGui.TextDisabled("One of: " + string.Join(", ", candidates.Select(c => plugin.Facts.NameOf(c.ItemId))));
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TableNextColumn();
                ImGui.TextDisabled(known.Count == 0 ? "Not seen yet" : "Not in the list");
            }

            ImGui.TableNextColumn();
            var plan = !skipped;
            if (ImGui.Checkbox("##plan", ref plan))
            {
                if (plan) config.SkippedJobs.Remove(jobId);
                else config.SkippedJobs.Add(jobId);
                config.Save();
                Missions.Refresh();
            }
            Tooltip(plan ? "Planned. Untick to leave this job out (kept for next time)." : "Not planned. Tick to include this job.");

            ImGui.TableNextColumn();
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
            ImGui.TextColored(Good, "Your bags already hold everything these missions need.");
        else
            ImGui.Text($"{plan.Gather.Count} item(s) to gather, {plan.Crystals.Count} crystal type(s), {plan.Other.Count} to buy or find elsewhere.");
        if (blocked > 0)
            ImGui.TextColored(Bad, $"{blocked} item(s) you can't gather yet: level too low or zone not unlocked (red rows).");
        if (crafts > 0)
            ImGui.TextColored(Warn, $"{crafts} craft(s) above your crafter level (see Crafts).");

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
        DrawTravelStatus(buyButton);
        if (!ImGui.BeginTable("gather", 5 + (goButton ? 1 : 0) + (buyButton ? 1 : 0), TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 65);
        ImGui.TableSetupColumn("Zone", ImGuiTableColumnFlags.WidthFixed, 170);
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch);
        if (goButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 30);
        if (buyButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableHeadersRow();

        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            var spot = line.Spot;

            ImGui.TableNextColumn();
            if (line.CanGather) ImGui.Text(line.Name);
            else ImGui.TextColored(Bad, line.Name);

            ImGui.TableNextColumn();
            ImGui.Text(line.Needed.ToString());

            ImGui.TableNextColumn();
            var levelBad = line.Issues.HasFlag(GatherIssue.LevelTooLow) || line.Issues.HasFlag(GatherIssue.JobLocked);
            var jobText = $"{Jobs.Abbrev(spot.JobId)} {spot.Level}";
            if (levelBad) ImGui.TextColored(Bad, jobText);
            else ImGui.Text(jobText);
            Tooltip(line.YourLevel > 0 ? $"Your {Jobs.Abbrev(spot.JobId)} is level {line.YourLevel}." : $"You haven't unlocked {Jobs.Abbrev(spot.JobId)}.");

            ImGui.TableNextColumn();
            var zone = spot.Zone.Length > 0 ? spot.Zone : "?";
            if (line.Issues.HasFlag(GatherIssue.ZoneLocked)) ImGui.TextColored(Bad, zone);
            else ImGui.Text(zone);
            if (line.OtherSpots.Count > 0)
                Tooltip("Also: " + string.Join("\n", line.OtherSpots
                    .Select(s => $"{Jobs.Abbrev(s.JobId)} {s.Level} · {(s.Zone.Length > 0 ? s.Zone : "?")}{(s.IsTimed ? " (timed)" : "")}")
                    .Distinct()));

            ImGui.TableNextColumn();
            ImGui.TextDisabled(string.Join(" · ", Notes(line)));

            if (goButton)
            {
                ImGui.TableNextColumn();
                if (ImGui.SmallButton("Go")) plugin.TryGatherBuddy(line.Name, spot.JobId);
                Tooltip("Find it with GatherBuddy.");
            }

            if (buyButton)
            {
                ImGui.TableNextColumn();
                if (line.AlsoSoldByVendor) DrawBuyButton(line.ItemId, line.Name);
            }

            ImGui.PopID();
        }
        ImGui.EndTable();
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
        if (line.AlsoSoldByVendor) yield return "Also sold by vendors";
    }

    private void DrawOther(IReadOnlyList<OtherLine> lines)
    {
        ImGui.TextDisabled("Not gatherable or craftable: buy it, or get it from monsters, retainers or the market board. " +
                           "Go teleports to the nearest attuned aetheryte and flags the vendor or where the monsters are; " +
                           "right-click it for other vendors and monsters. Monster spots are their biggest camp from players' sightings " +
                           "(Teamcraft); ~ marks only the Hunting Log's area.");
        if (plugin.Sightings.Error is { } sightingError)
        {
            ImGui.TextColored(Warn, sightingError);
            ImGui.SameLine();
            if (ImGui.SmallButton("Retry##sightings")) plugin.Sightings.Retry();
        }
        else if (plugin.Sightings.Loading)
        {
            ImGui.TextDisabled("Downloading monster spawn data (once a week)...");
        }
        var travel = plugin.Travel;
        if (travel.Status is { } status) ImGui.TextColored(travel.Succeeded ? Good : Warn, status);

        if (!ImGui.BeginTable("other", 4, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Need", ImGuiTableColumnFlags.WidthFixed, 40);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 30);
        ImGui.TableHeadersRow();
        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            ImGui.TableNextColumn();
            ImGui.Text(line.Name);
            ImGui.TableNextColumn();
            ImGui.Text(line.Needed.ToString());

            ImGui.TableNextColumn();
            var lookup = plugin.Sources.Get(line.ItemId);
            var destinations = lookup.Sources is { } sources ? travel.Destinations(sources) : [];
            var best = destinations.FirstOrDefault();
            if (lookup.Loading)
            {
                ImGui.TextDisabled(line.SoldByVendor ? "Sold by NPC vendors · looking up where..." : "Looking up where...");
            }
            else if (lookup.Error is { } error)
            {
                ImGui.TextColored(Warn, line.SoldByVendor ? $"Sold by NPC vendors ({error})" : $"Drop or other source ({error})");
                ImGui.SameLine();
                if (ImGui.SmallButton("Retry")) plugin.Sources.Retry(line.ItemId);
            }
            else if (best == null)
            {
                if (line.SoldByVendor) ImGui.Text("Sold by NPC vendors");
                else ImGui.TextColored(Warn, "No vendor or monster known: market board, retainers or other");
            }
            else
            {
                var text = $"{(best.IsVendor ? "Buy from" : "Drops from")} {best.Who} · {best.Zone}{best.Coords}";
                if (best.CanGo) ImGui.Text(text);
                else ImGui.TextColored(Warn, text);
                Tooltip(string.Join("\n", destinations.Take(15).Select(Describe)) +
                        (destinations.Count > 15 ? $"\n...and {destinations.Count - 15} more" : ""));
            }

            ImGui.TableNextColumn();
            if (best != null)
            {
                if (!best.CanGo) ImGui.BeginDisabled();
                if (ImGui.SmallButton("Go")) travel.Go(line.Name, best);
                if (!best.CanGo) ImGui.EndDisabled();
                if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("sources");
                Tooltip(best.CanGo
                    ? $"Teleport for {best.Who} in {best.Zone}{(best.Coords.Length > 0 ? " and flag the spot" : "")}. Right-click for other places."
                    : $"Nowhere you can teleport to: {best.Problem}.");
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
    /// "Can craft 2 of 5 now" or what's missing, with the shortfall in the tooltip.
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

        var missing = r.Missing
            .Select(m => $"{plugin.Facts.NameOf(m.ItemId) ?? $"Item #{m.ItemId}"}: {m.Amount} more")
            .ToList();
        if (r.CanCraft > 0) ImGui.TextColored(Warn, $"Can craft {r.CanCraft} of {r.Crafts} now");
        else ImGui.TextDisabled(missing.Count == 1 ? $"Missing {missing[0]}" : $"Missing {missing.Count} ingredients");
        Tooltip("Still short for all of them:\n" + string.Join("\n", missing) +
                "\n\nCounts what's in your bags now; rows that share an ingredient are each checked on their own.");
    }

    /// <summary>The last teleport's result, on tabs that have Buy or Go buttons.</summary>
    private void DrawTravelStatus(bool show)
    {
        if (show && plugin.Travel.Status is { } status)
            ImGui.TextColored(plugin.Travel.Succeeded ? Good : Warn, status);
    }

    /// <summary>
    /// Buy, for an item NPCs also sell: teleports to the aetheryte nearest
    /// the best vendor you can reach and flags the vendor. Right-click for
    /// the other vendors.
    /// </summary>
    private void DrawBuyButton(uint itemId, string itemName)
    {
        var lookup = plugin.Sources.Get(itemId);
        if (lookup.Loading)
        {
            ImGui.BeginDisabled();
            ImGui.SmallButton("Buy");
            ImGui.EndDisabled();
            Tooltip("Looking up which vendors sell it...");
            return;
        }
        if (lookup.Error is { } error)
        {
            if (ImGui.SmallButton("Buy")) plugin.Sources.Retry(itemId);
            Tooltip($"{error}. Click to try again.");
            return;
        }

        var vendors = plugin.Travel.Destinations(lookup.Sources!).Where(d => d.IsVendor).ToList();
        var best = vendors.FirstOrDefault();
        if (best is not { CanGo: true })
        {
            ImGui.BeginDisabled();
            ImGui.SmallButton("Buy");
            ImGui.EndDisabled();
            Tooltip(best == null
                ? "Sold by NPCs, but no vendor's location is known."
                : "No vendor you can teleport to:\n" + string.Join("\n", vendors.Take(15).Select(Describe)));
            return;
        }

        if (ImGui.SmallButton("Buy")) plugin.Travel.Go(itemName, best);
        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) ImGui.OpenPopup("vendors");
        Tooltip($"Teleport for {best.Who}{(best.What.Length > 0 ? $" ({best.What})" : "")} in {best.Zone}{best.Coords}" +
                $"{(best.HasSpot ? " and flag them" : "")}." +
                (vendors.Count > 1 ? $"\nRight-click for the other {vendors.Count - 1} vendor(s)." : ""));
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
            if (ImGui.Selectable($"{d.Who}{(d.What.Length > 0 ? $" ({d.What})" : "")} · {d.Zone}{d.Coords}", false,
                    d.CanGo ? ImGuiSelectableFlags.None : ImGuiSelectableFlags.Disabled))
                plugin.Travel.Go(itemName, d);
            if (!d.CanGo) Tooltip(d.Problem!);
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
        ImGui.TextDisabled("In order: make lower steps first, they feed the later ones. " +
                           "Craft switches to that job's gearset and opens the recipe. " +
                           "Buy, on items NPCs sell, teleports to a vendor and flags them.");
        var launcher = plugin.Launcher;
        if (launcher.Status is { } status) ImGui.TextColored(launcher.Succeeded ? Good : Warn, status);
        var buyButton = lines.Any(l => l.AlsoSoldByVendor);
        DrawTravelStatus(buyButton);

        if (!ImGui.BeginTable("crafts", buyButton ? 8 : 7, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Step", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableSetupColumn("Craft", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 65);
        ImGui.TableSetupColumn("Crafts", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableSetupColumn("Makes", ImGuiTableColumnFlags.WidthFixed, 45);
        ImGui.TableSetupColumn("Notes", ImGuiTableColumnFlags.WidthStretch);
        if (buyButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 35);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, 50);
        ImGui.TableHeadersRow();
        var currentJob = CraftLauncher.CurrentJob;
        var i = 0;
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            ImGui.TableNextColumn();
            ImGui.Text(line.Step.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(line.Name);
            ImGui.TableNextColumn();
            var job = $"{Jobs.Abbrev(line.JobId)} {line.RecipeLevel}";
            if (line.LevelTooLow) ImGui.TextColored(Bad, job);
            else ImGui.Text(job);
            ImGui.TableNextColumn();
            ImGui.Text(line.Crafts.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(line.Makes.ToString());
            ImGui.TableNextColumn();
            DrawReadiness(line);
            var notes = new List<string>();
            if (line.LevelTooLow)
                notes.Add(line.YourLevel > 0 ? $"Your {Jobs.Abbrev(line.JobId)} is {line.YourLevel}" : $"{Jobs.Abbrev(line.JobId)} not unlocked");
            if (line.AlsoSoldByVendor) notes.Add("Also sold by vendors");
            if (notes.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled("· " + string.Join(" · ", notes));
            }

            if (buyButton)
            {
                ImGui.TableNextColumn();
                if (line.AlsoSoldByVendor) DrawBuyButton(line.ItemId, line.Name);
            }

            ImGui.TableNextColumn();
            if (launcher.IsBusy) ImGui.BeginDisabled();
            if (ImGui.SmallButton("Craft")) launcher.Start(line);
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
        ImGui.TextDisabled("Already in your inventory, crystal bag, saddlebag or armoury chest, so left off the lists.");
        if (!ImGui.BeginTable("covered", 3, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Using", ImGuiTableColumnFlags.WidthFixed, 50);
        ImGui.TableSetupColumn("Held", ImGuiTableColumnFlags.WidthFixed, 50);
        ImGui.TableHeadersRow();
        foreach (var line in lines)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.Text(line.Name);
            ImGui.TableNextColumn();
            ImGui.Text(line.Used.ToString());
            ImGui.TableNextColumn();
            ImGui.Text(line.Held.ToString());
        }
        ImGui.EndTable();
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
