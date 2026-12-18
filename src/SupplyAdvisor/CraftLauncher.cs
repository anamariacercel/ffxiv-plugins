using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>
/// Gets you ready to craft one item: switches to that crafter's gearset if
/// needed, then opens the recipe in the crafting log. The job change takes a
/// moment, so this runs as small steps on the framework thread.
/// </summary>
internal sealed class CraftLauncher : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private enum Stage
    {
        Idle,
        ClosingLog,
        Switching,
    }

    private readonly IFramework framework;
    private readonly ICondition condition;
    private Stage stage = Stage.Idle;
    private DateTime deadline;
    private uint jobId;
    private uint recipeId;
    private int gearsetId;
    private string name = string.Empty;

    public CraftLauncher(IFramework framework, ICondition condition)
    {
        this.framework = framework;
        this.condition = condition;
        framework.Update += OnUpdate;
    }

    public bool IsBusy => stage != Stage.Idle;

    /// <summary>What happened last, to show under the Crafts tab.</summary>
    public string? Status { get; private set; }

    /// <summary>True when the last attempt opened the recipe.</summary>
    public bool Succeeded { get; private set; }

    public static uint CurrentJob => Plugin.PlayerState.IsLoaded ? Plugin.PlayerState.ClassJob.RowId : 0;

    public void Dispose() => framework.Update -= OnUpdate;

    public void Start(CraftLine craft)
    {
        if (IsBusy) return;
        jobId = craft.JobId;
        recipeId = craft.RecipeId;
        name = craft.Name;
        Succeeded = false;

        if (IsSynthesizing())
        {
            Status = "Finish the synthesis you're on first.";
            return;
        }

        if (CurrentJob == jobId)
        {
            Open();
            return;
        }

        if (condition.Any(ConditionFlag.InCombat, ConditionFlag.BetweenAreas, ConditionFlag.Casting, ConditionFlag.Gathering))
        {
            Status = "Can't change job right now (in combat, casting, gathering or loading).";
            return;
        }

        if (GameActions.GearsetFor(jobId) is not { } gearset)
        {
            Status = $"You have no {Jobs.Abbrev(jobId)} gearset. Switch to {Jobs.Abbrev(jobId)} once and save a gearset, then try again.";
            return;
        }
        gearsetId = gearset;
        deadline = DateTime.UtcNow + Timeout;

        if (CraftingLogOpen())
        {
            GameActions.CloseRecipeLog();
            stage = Stage.ClosingLog;
            Status = "Closing the crafting log…";
        }
        else
        {
            Equip();
        }
    }

    private void OnUpdate(IFramework _)
    {
        if (stage == Stage.Idle) return;

        if (DateTime.UtcNow > deadline)
        {
            Status = stage == Stage.ClosingLog
                ? "The crafting log didn't close. Close it and try again."
                : $"The job didn't change to {Jobs.Abbrev(jobId)}. Try the gearset yourself, then press the button again.";
            stage = Stage.Idle;
            return;
        }

        switch (stage)
        {
            case Stage.ClosingLog when !CraftingLogOpen():
                Equip();
                break;
            case Stage.Switching when CurrentJob == jobId:
                stage = Stage.Idle;
                Open();
                break;
        }
    }

    private void Equip()
    {
        var result = GameActions.EquipGearset(gearsetId);
        Plugin.Log.Debug($"EquipGearset({gearsetId}) for {Jobs.Abbrev(jobId)} -> {result}");
        stage = Stage.Switching;
        deadline = DateTime.UtcNow + Timeout;
        Status = $"Switching to {Jobs.Abbrev(jobId)}…";
    }

    private void Open()
    {
        GameActions.OpenRecipe(recipeId);
        Status = $"Opened {name} ({Jobs.Abbrev(jobId)}).";
        Succeeded = true;
    }

    /// <summary>
    /// The crafting log is open, or the game is still in crafting mode after
    /// closing it: either way it won't change job yet.
    /// </summary>
    private bool CraftingLogOpen() =>
        GameState.IsAddonVisible("RecipeNote") ||
        condition[ConditionFlag.PreparingToCraft] || condition[ConditionFlag.Crafting];

    /// <summary>In the middle of a synthesis (its window is up), not just looking at the log.</summary>
    private bool IsSynthesizing() =>
        condition[ConditionFlag.ExecutingCraftingAction] || GameState.IsAddonVisible("Synthesis");
}
