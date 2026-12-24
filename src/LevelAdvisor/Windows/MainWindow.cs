using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using LevelAdvisor.Core;
using SupplyAdvisor.Core;

namespace LevelAdvisor.Windows;

/// <remarks>
/// Built like Supply Advisor's window to work without a mouse (Steam Deck,
/// controller): widths follow the font scale, buttons can be larger, nothing
/// needed is only in a tooltip, and the aetheryte list opens from an arrow.
/// </remarks>
public sealed class MainWindow : Window
{
    private static readonly Vector4 Good = new(0.5f, 0.9f, 0.5f, 1f);
    private static readonly Vector4 Warn = new(1f, 0.75f, 0.3f, 1f);
    private static readonly Vector4 Bad = new(1f, 0.4f, 0.4f, 1f);
    private static readonly Vector4 Accent = new(0.55f, 0.75f, 1f, 1f);

    private const ImGuiTableFlags TableFlags =
        ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable;

    /// <summary>Gear this many levels below the job is worth replacing.</summary>
    private const int GearBehind = 8;

    private static readonly uint[] Gatherers = [Jobs.Miner, Jobs.Botanist, Jobs.Fisher];

    private readonly Plugin plugin;
    private int pushedStyles;
    private bool selectCurrentJob = true;

    public MainWindow(Plugin plugin)
        : base("Level Advisor###LevelAdvisorMain")
    {
        this.plugin = plugin;
        Size = new Vector2(860, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen()
    {
        selectCurrentJob = true;
        plugin.Planner.Refresh();
    }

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
            ImGui.TextWrapped("Log in to a character to plan your leveling.");
            return;
        }

        plugin.Planner.Update();
        var jobs = plugin.Tracker.Jobs;
        if (jobs.Count == 0)
        {
            ImGui.TextDisabled("Reading your levels...");
            return;
        }

        DrawHeader();
        ImGui.Separator();

        if (!ImGui.BeginTabBar("jobs")) return;
        var current = Player.CurrentJob;
        foreach (var jobId in Gatherers)
        {
            var flags = selectCurrentJob && jobId == current ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
            var label = jobs.TryGetValue(jobId, out var job)
                ? $"{plugin.Data.JobName(jobId)} {job.Level}###{jobId}"
                : $"{plugin.Data.JobName(jobId)}###{jobId}";
            if (!ImGui.BeginTabItem(label, flags)) continue;
            if (job != null) DrawGatherer(job);
            else ImGui.TextWrapped($"You haven't unlocked {plugin.Data.JobName(jobId)} yet.");
            ImGui.EndTabItem();
        }
        var missionsFlags = selectCurrentJob && Jobs.IsCrafter(current) ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
        if (ImGui.BeginTabItem("Grand Company missions###missions", missionsFlags))
        {
            DrawMissions();
            ImGui.EndTabItem();
        }
        selectCurrentJob = false;
        ImGui.EndTabBar();
    }

    private void DrawHeader()
    {
        var today = plugin.Missions.Today();
        var resetIn = MissionDay.NextReset(DateTimeOffset.UtcNow) - DateTimeOffset.UtcNow;
        ImGui.AlignTextToFramePadding();
        var rested = Player.Rested;
        if (rested > 0) ImGui.TextColored(Accent, $"Rested: +50% EXP for the next {rested:N0} bonus EXP");
        else ImGui.TextDisabled("No rested EXP");
        ImGui.SameLine();
        ImGui.TextDisabled($"· new missions in {resetIn.Hours}h {resetIn.Minutes:D2}m");

        ImGui.SameLine();
        var x = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(Math.Max(x, x + ImGui.GetContentRegionAvail().X - ButtonWidth("Settings")));
        if (ActionButton("Settings")) plugin.ToggleConfigUi();

        if (today is not { Items.Count: > 0 })
            WrappedColored(Warn, "Today's Grand Company missions haven't been seen yet: open Timers (Duty menu → Timers) and " +
                                 "select Grand Company Supply & Provisioning Missions, or talk to your Personnel Officer. " +
                                 "Until then the plan uses one of the items your level can be asked for.");

        var nav = plugin.Navigator;
        if (nav.Status is { } status) WrappedColored(nav.Succeeded ? Good : Warn, status);
    }

    // --- A gatherer's plan ---------------------------------------------------

    private void DrawGatherer(JobState job)
    {
        var data = plugin.Data;
        var exp = data.Exp;
        var jobId = job.JobId;

        // Level and EXP.
        var toNext = exp.ToNext(job.Level);
        ImGui.AlignTextToFramePadding();
        if (toNext > 0)
        {
            ImGui.Text($"{data.JobName(jobId)} {job.Level}");
            ImGui.SameLine();
            ImGui.ProgressBar((float)job.Exp / toNext, new Vector2(Scaled(220), 0), $"{job.Exp:N0} / {toNext:N0}");
            ImGui.SameLine();
            ImGui.TextDisabled($"{toNext - job.Exp:N0} to level {job.Level + 1}");
        }
        else
        {
            ImGui.TextColored(Good, $"{data.JobName(jobId)} {job.Level}: level cap reached.");
            return;
        }

        DrawSession(jobId, toNext - job.Exp);
        DrawGearCheck(jobId, job.Level);

        if (!plugin.Planner.Plans.TryGetValue(jobId, out var plan))
        {
            ImGui.TextDisabled("Planning...");
            return;
        }

        // Plan length and summary.
        ImGui.Spacing();
        ImGui.AlignTextToFramePadding();
        ImGui.Text($"Plan to level {plan.TargetLevel}");
        ImGui.SameLine();
        if (ImGui.ArrowButton("##fewer", ImGuiDir.Left)) ChangeLevelsAhead(-1);
        Tooltip("Plan fewer levels ahead.");
        ImGui.SameLine();
        if (ImGui.ArrowButton("##more", ImGuiDir.Right)) ChangeLevelsAhead(1);
        Tooltip("Plan more levels ahead.");
        ImGui.SameLine();
        var zones = plan.Steps.OfType<GrindStep>().Select(s => s.Spot.TerritoryId)
            .Aggregate((Count: 0, Last: 0u), (acc, t) => t == acc.Last ? acc : (acc.Count + 1, t)).Count;
        ImGui.TextDisabled($"~{plan.TotalGathers:N0} {(jobId == Jobs.Fisher ? "catches" : "gathers")}" +
                           $"{(plan.TotalMinutes > 0 ? $", {Duration(plan.TotalMinutes)} of gathering" : "")}" +
                           $"{(zones > 1 ? $", {zones} zones" : "")}");

        var multiplier = plugin.Planner.Multiplier(jobId);
        DimWrapped($"Counts use the game's EXP table{(Math.Abs(multiplier - 1) > 0.005 ? $" × {multiplier:0.00}" : "")}" +
                   $"{(job.Rested > 0 ? " and your rested EXP" : "")}. Each gather counts once, however many items it gives." +
                   (jobId == Jobs.Fisher ? " Fishing assumes the middle fish of each hole; GatherBuddy (Find) picks the bait." : ""));

        DrawSteps(plan, job);

        foreach (var hint in plan.Hints)
            WrappedColored(Warn, $"Faster from level {hint.Level}: {hint.Item.Name} at {hint.Spot.Where} gives " +
                                 $"{hint.ExpPerGather:N0} EXP a gather (vs {hint.BestOpenExpPerGather:N0}). " +
                                 $"Attune an aetheryte in {hint.Spot.Zone} to use it.");
        if (plan.Problem is { } problem) WrappedColored(Bad, problem);

        DrawTips(jobId, job.Level);
    }

    private void DrawSession(uint jobId, long remaining)
    {
        var now = DateTimeOffset.UtcNow;
        var rate = plugin.Tracker.RateFor(jobId);
        var perHour = rate.PerHour(now);
        var samples = plugin.Configuration.Calibration.GetValueOrDefault(jobId);
        var parts = new List<string>();
        if (rate.SessionTotal > 0) parts.Add($"This session: +{rate.SessionTotal:N0} EXP");
        if (perHour is { } r)
        {
            parts.Add($"{r:N0} EXP/hour lately");
            if (rate.TimeFor(remaining, now) is { } eta) parts.Add($"next level in ~{Duration(eta.TotalMinutes)}");
        }
        if (parts.Count > 0) ImGui.TextColored(Accent, string.Join(" · ", parts));

        var count = samples?.Count ?? 0;
        if (count >= Calibration.MinSamples)
            DimWrapped($"Your gathers give {Calibration.Factor(samples):P0} of the EXP table (measured over {count} gathers)" +
                       (plugin.Configuration.UseCalibration ? "; the plan counts with that." : "; not used (settings)."));
        else
            DimWrapped($"Measuring your EXP per gather: {count} of {Calibration.MinSamples} gathers so far.");
        if (plugin.Tracker.LastMeasured is { } last && last.JobId == jobId)
            DimWrapped($"Last gather: {last.Item}, {last.Exp:N0} EXP (table: {last.Expected:N0}).");
    }

    private void DrawGearCheck(uint jobId, int level)
    {
        if (!plugin.Planner.Gear.TryGetValue(jobId, out var gear))
        {
            DimWrapped($"Save a gearset for {plugin.Data.JobName(jobId)} to have its gear checked.");
            return;
        }
        var behind = level - gear.Average;
        if (behind >= GearBehind)
            WrappedColored(Warn, $"Your {Jobs.Abbrev(jobId)} gearset averages level {gear.Average:0} ({behind:0} behind). " +
                                 "Newer gear gathers more per swing and more HQ, which also doubles mission EXP: " +
                                 "the market board or the Grand Company and guild vendors sell it.");
    }

    private void ChangeLevelsAhead(int delta)
    {
        var config = plugin.Configuration;
        config.LevelsAhead = Math.Clamp(config.LevelsAhead + delta, 1, 100);
        config.Save();
        plugin.Planner.Refresh();
    }

    private void DrawSteps(LevelPlan plan, JobState job)
    {
        if (plan.Steps.Count == 0) return;
        var findButton = plugin.HasGatherBuddy;
        var columns = 5 + (findButton ? 1 : 0);
        if (!ImGui.BeginTable("steps", columns, TableFlags, new Vector2(0, Math.Max(ImGui.GetContentRegionAvail().Y - Scaled(90), Scaled(160)))))
            return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Levels", ImGuiTableColumnFlags.WidthFixed, Scaled(70));
        ImGui.TableSetupColumn("Do", ImGuiTableColumnFlags.WidthStretch, 1.3f);
        ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("How much", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, Math.Max(ActionWidth("Go", arrow: true), ButtonWidth("Turn in")));
        if (findButton) ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ButtonWidth("Find"));
        ImGui.TableHeadersRow();

        Node? previous = null;
        var i = 0;
        foreach (var step in plan.Steps)
        {
            ImGui.TableNextRow();
            ImGui.PushID(i++);
            switch (step)
            {
                case MissionStep m:
                    DrawMissionStep(m, findButton);
                    if (m.Spot != null) previous = m.Spot;
                    break;
                case GrindStep g:
                    DrawGrindStep(g, previous, findButton);
                    previous = g.Spot;
                    break;
            }
            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    private void DrawMissionStep(MissionStep step, bool findButton)
    {
        var mission = step.Mission;
        var held = plugin.Planner.Held.GetValueOrDefault(mission.ItemId);
        var toGather = Math.Max(0, mission.Quantity - held);

        Cell();
        ImGui.Text(Levels(step));

        Cell();
        ImGui.TextColored(Accent, "Grand Company provisioning");
        var item = $"{mission.Quantity} × {mission.Name}";
        if (step.Problem != null) WrappedColored(Bad, item);
        else ImGui.TextWrapped(item);
        if (!mission.Known)
        {
            var options = plugin.Planner.Missions.GetValueOrDefault(mission.JobId) ?? [];
            DimWrapped(options.Count > 1
                ? $"Not seen yet: one of {string.Join(", ", options.Select(o => o.Mission.Name))}"
                : "Not seen yet today");
        }

        Cell();
        if (step.Problem is { } problem) WrappedColored(Bad, problem);
        else if (toGather == 0) ImGui.TextColored(Good, "In your bags");
        else if (step.Spot is { } spot) WhereText(spot, null);

        Cell();
        if (step.Problem == null)
        {
            ImGui.TextWrapped($"+{step.TurnInExp:N0} EXP turn-in");
            DimWrapped($"HQ pays double: +{step.TurnInExp * 2:N0}");
            if (toGather > 0)
                DimWrapped($"Gather {toGather}{(held > 0 ? $" (have {held})" : "")}: +{step.GatherExp:N0} EXP");
        }

        Cell();
        if (step.Problem == null && toGather > 0 && step.Spot is { } go) GoButton(go, $"{mission.Name} for the mission");
        if (step.Problem == null)
        {
            var gc = Player.GrandCompany;
            if (ActionButton("Turn in")) plugin.Navigator.GoTurnIn(gc);
            Tooltip(plugin.Data.TurnIn(gc) is { } t
                ? $"Teleport to {plugin.Data.AetheryteName(t.Aetheryte)}: {t.Where}."
                : "Join a Grand Company to take its missions.");
        }

        if (findButton)
        {
            Cell();
            if (step.Problem == null && toGather > 0) FindButton(mission.Name, mission.JobId);
        }
    }

    private void DrawGrindStep(GrindStep step, Node? previous, bool findButton)
    {
        var spot = step.Spot;
        var fishing = spot.IsFishing;

        Cell();
        ImGui.Text(Levels(step));

        Cell();
        ImGui.TextWrapped(fishing ? $"Fish at {spot.Area}" : $"Gather {step.Item.Name}");
        DimWrapped(fishing
            ? $"Hole level {spot.NodeLevel}; counts {step.Item.Name} (Lv {step.Item.Level})"
            : $"Item level {step.Item.Level}, {step.ExpPerGather:N0} EXP a gather");

        Cell();
        WhereText(spot, previous);

        Cell();
        ImGui.TextWrapped(fishing
            ? $"~{step.Gathers:N0} catches"
            : $"~{step.Gathers:N0} gathers ({step.Visits:N0} nodes)");
        DimWrapped($"~{Duration(step.Minutes)} · +{step.ExpGained:N0} EXP");

        Cell();
        GoButton(spot, fishing ? $"Fishing at {spot.Area}" : step.Item.Name);

        if (findButton)
        {
            Cell();
            FindButton(step.Item.Name, spot.JobId);
        }
    }

    private void WhereText(Node spot, Node? previous)
    {
        var same = previous != null && previous.TerritoryId == spot.TerritoryId;
        var inZone = plugin.Navigator.InZone(spot);
        ImGui.TextWrapped(spot.Where);
        var note = new List<string>();
        if (spot.Coords.Length > 0) note.Add(spot.Coords);
        if (inZone) note.Add("you're here");
        else if (same) note.Add("same zone");
        else if (plugin.Navigator.AetherytesFor(spot).FirstOrDefault() is var a and > 0)
            note.Add($"via {plugin.Data.AetheryteName(a)}");
        if (note.Count > 0) DimWrapped(string.Join(" · ", note));
    }

    /// <summary>Teleports to the nearest attuned aetheryte and flags the spot; the arrow picks another aetheryte.</summary>
    private void GoButton(Node spot, string what)
    {
        var aetherytes = plugin.Navigator.AetherytesFor(spot);
        var inZone = plugin.Navigator.InZone(spot);
        var canGo = inZone || aetherytes.Count > 0 || spot.X != null;
        if (!canGo) ImGui.BeginDisabled();
        if (ActionButton(inZone ? "Flag" : "Go")) plugin.Navigator.Go(spot, what);
        if (!canGo) ImGui.EndDisabled();
        Tooltip(inZone
            ? "You're in this zone: put the map flag on the spot."
            : aetherytes.Count > 0
                ? $"Teleport to {plugin.Data.AetheryteName(aetherytes[0])} and flag the spot on the map."
                : "No attuned aetheryte in this zone.");

        if (inZone || aetherytes.Count < 2) return;
        ImGui.SameLine();
        if (ImGui.ArrowButton("##aetherytes", ImGuiDir.Down)) ImGui.OpenPopup("aetherytes");
        Tooltip("Pick another aetheryte in the zone.");
        if (!ImGui.BeginPopup("aetherytes")) return;
        foreach (var a in aetherytes)
        {
            if (ImGui.Selectable(plugin.Data.AetheryteName(a), false, ImGuiSelectableFlags.None,
                    new Vector2(0, ImGui.GetFrameHeight())))
                plugin.Navigator.Go(spot, what, a);
        }
        ImGui.EndPopup();
    }

    private void FindButton(string itemName, uint jobId)
    {
        if (ActionButton("Find")) plugin.TryGatherBuddy(itemName, jobId);
        Tooltip(jobId == Jobs.Fisher
            ? "Send to GatherBuddy (/gatherfish): the hole, the bait and the timing."
            : "Send to GatherBuddy (/gather): marks the nearest node.");
    }

    private void DrawTips(uint jobId, int level)
    {
        var tips = new List<string>();
        if (level < 50)
            tips.Add("Gathering leves (Levemetes in each city and camp) and your class quests every 5 levels add big chunks of EXP.");
        if (level >= 50)
            tips.Add("From level 50, collectables turned in for scrips pay far more EXP per gather than regular items.");
        if (jobId != Jobs.Fisher)
            tips.Add("The first gather of an item new to your gathering log pays bonus EXP: grab new items when you pass them.");
        if (tips.Count == 0) return;
        ImGui.Spacing();
        foreach (var tip in tips) DimWrapped("Tip: " + tip);
    }

    // --- Grand Company missions for every job --------------------------------

    private void DrawMissions()
    {
        DimWrapped("What today's supply (crafter) and provisioning (gatherer) missions are worth to each job. " +
                   "One turn-in a day per job; HQ items pay double. Supply Advisor (/gcsupply) plans the materials for the crafts.");
        var gc = Player.GrandCompany;
        if (plugin.Data.TurnIn(gc) is { } turnIn)
        {
            ImGui.AlignTextToFramePadding();
            ImGui.Text($"Turn in to {turnIn.Where}.");
            ImGui.SameLine();
            if (ActionButton("Teleport")) plugin.Navigator.GoTurnIn(gc);
        }
        else
        {
            WrappedColored(Warn, "Join a Grand Company (from the main story, around level 20) to take its missions.");
        }

        if (!ImGui.BeginTable("missions", 6, TableFlags)) return;
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, Scaled(65));
        ImGui.TableSetupColumn("Mission", ImGuiTableColumnFlags.WidthStretch, 2f);
        ImGui.TableSetupColumn("Have", ImGuiTableColumnFlags.WidthFixed, Scaled(55));
        ImGui.TableSetupColumn("EXP (NQ / HQ)", ImGuiTableColumnFlags.WidthStretch, 1.2f);
        ImGui.TableSetupColumn("Worth", ImGuiTableColumnFlags.WidthStretch, 1f);
        ImGui.TableSetupColumn("Done", ImGuiTableColumnFlags.WidthFixed, Math.Max(ImGui.CalcTextSize("Done").X, ImGui.GetFrameHeight()));
        ImGui.TableHeadersRow();

        var jobs = plugin.Tracker.Jobs;
        foreach (var jobId in Jobs.DisplayOrder)
        {
            if (!jobs.TryGetValue(jobId, out var job)) continue;
            ImGui.TableNextRow();
            ImGui.PushID((int)jobId);
            var done = plugin.Missions.IsDone(jobId);
            var values = plugin.Planner.Missions.GetValueOrDefault(jobId) ?? [];

            Cell();
            ImGui.Text($"{Jobs.Abbrev(jobId)} {job.Level}");

            if (done)
            {
                Cell();
                ImGui.TextDisabled("Turned in today");
                Cell();
                Cell();
                Cell();
            }
            else if (values.Count == 0)
            {
                Cell();
                ImGui.TextDisabled(job.Level >= plugin.Data.Exp.MaxLevel ? "Level cap" : "No mission at this level");
                Cell();
                Cell();
                Cell();
            }
            else
            {
                var first = values[0];
                var known = first.Mission.Known;
                Cell();
                if (known) ImGui.TextWrapped($"{first.Mission.Quantity} × {first.Mission.Name}");
                else DimWrapped("One of: " + string.Join(", ", values.Select(v => $"{v.Mission.Quantity} × {v.Mission.Name}")));

                Cell();
                if (known)
                {
                    var have = plugin.Planner.Held.GetValueOrDefault(first.Mission.ItemId);
                    if (have >= first.Mission.Quantity) ImGui.TextColored(Good, $"{have}, enough");
                    else ImGui.Text(have.ToString());
                }

                Cell();
                ImGui.TextWrapped($"{first.RewardExp:N0} / {first.RewardExp * 2:N0}");

                Cell();
                var worth = $"{first.LevelsNq:0.0} / {first.LevelsHq:0.0} levels";
                if (first.LevelsNq >= 1) ImGui.TextColored(Good, worth);
                else ImGui.Text(worth);
                DimWrapped($"{(double)first.RewardExp / Math.Max(1, plugin.Data.Exp.ToNext(job.Level)):P0} of this level");
            }

            Cell();
            if (ImGui.Checkbox("##done", ref done))
            {
                plugin.Missions.SetDone(jobId, done);
                plugin.Planner.Refresh();
            }
            Tooltip("Ticks itself when the plugin sees the turn-in's EXP. Clears at the daily reset.");

            ImGui.PopID();
        }
        ImGui.EndTable();
    }

    // --- Sizing and controls -------------------------------------------------

    private static string Levels(PlanStep step) =>
        step.LevelAfter > step.LevelBefore ? $"{step.LevelBefore} → {step.LevelAfter}" : $"{step.LevelBefore}";

    private static string Duration(double minutes) =>
        minutes < 1 ? "<1 min" : minutes < 60 ? $"{minutes:0} min" : $"{(int)(minutes / 60)}h {(int)(minutes % 60):D2}m";

    /// <summary>A width in unscaled pixels, grown with Dalamud's font scale.</summary>
    private static float Scaled(float px) => px * ImGuiHelpers.GlobalScale;

    private float MinButtonWidth => plugin.Configuration.LargeControls ? Scaled(52) : 0;

    private float ButtonWidth(string label)
    {
        var visible = label.Split("##")[0];
        return Math.Max(ImGui.CalcTextSize(visible).X + ImGui.GetStyle().FramePadding.X * 2, MinButtonWidth);
    }

    private float ActionWidth(string label, bool arrow = false) =>
        ButtonWidth(label) + (arrow ? ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight() : 0);

    private bool ActionButton(string label) => ImGui.Button(label, new Vector2(ButtonWidth(label), 0));

    /// <summary>Next table cell, with text lined up with the buttons in the row.</summary>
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
}
