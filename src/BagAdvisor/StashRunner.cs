using BagAdvisor.Core;
using Dalamud.Plugin.Services;

namespace BagAdvisor;

/// <summary>
/// Moves inventory items into the saddlebag, one at a time, while the
/// saddlebag window is open. Each step re-reads the bags and re-plans, so it
/// never acts on a stale picture: if you move something by hand, or the game
/// refuses a move, the next step simply sees the new state.
/// </summary>
internal sealed class StashRunner : IDisposable
{
    // How many ticks a move may take to show up before we give up on it.
    private const int MaxWaitsForSameMove = 6;

    private readonly IFramework framework;
    private readonly Plugin plugin;

    private Move? lastMove;
    private int waits;
    private int moved;
    private int budget;
    private DateTime nextStepAt;
    private bool saddlebagWasOpen;
    private DateTime? autoStartAt;

    public StashRunner(IFramework framework, Plugin plugin)
    {
        this.framework = framework;
        this.plugin = plugin;
        framework.Update += OnUpdate;
    }

    public bool IsRunning { get; private set; }
    public string? Status { get; private set; }

    /// <summary>The moves that would be made right now (for the button label and preview).</summary>
    public StashPlan Preview() => Plan(GameBags.ReadSlots(), GameBags.ProtectedItems(), plugin.Items.StackSize);

    /// <summary>Worn and gearset pieces (and their glamours) stay put: moving one would break the gearset.</summary>
    public static StashPlan Plan(IReadOnlyList<BagSlot> slots, IReadOnlyDictionary<uint, string> protectedItems,
        Func<uint, uint> stackSize) =>
        StashPlanner.Plan(slots, stackSize, s => protectedItems.ContainsKey(s.ItemId));

    public void Start()
    {
        if (IsRunning) return;
        if (!plugin.IsSaddlebagOpen)
        {
            Status = "Open the saddlebag first.";
            return;
        }

        var plan = Preview();
        if (plan.Moves.Count == 0)
        {
            Status = plan.SkippedNoRoom > 0 ? "Saddlebag is full." : "Nothing to stash.";
            return;
        }

        IsRunning = true;
        moved = 0;
        // Room for every planned move plus a few re-plans; stops a runaway loop.
        budget = plan.Moves.Count + 10;
        lastMove = null;
        waits = 0;
        nextStepAt = DateTime.UtcNow;
        Status = $"Stashing {plan.Moves.Count} stack(s)…";
    }

    public void Stop(string reason)
    {
        if (!IsRunning) return;
        IsRunning = false;
        Status = $"{reason} Moved {moved} stack(s) to the saddlebag.";
        Plugin.Chat.Print($"[Bag Advisor] {Status}");
    }

    private void OnUpdate(IFramework _)
    {
        var open = plugin.IsSaddlebagOpen;
        if (open && !saddlebagWasOpen && plugin.Configuration.AutoStashOnOpen)
            autoStartAt = DateTime.UtcNow.AddSeconds(1); // let the saddlebag contents load
        if (!open) autoStartAt = null;
        saddlebagWasOpen = open;

        if (autoStartAt is { } at && DateTime.UtcNow >= at)
        {
            autoStartAt = null;
            if (Preview().Moves.Count > 0) Start();
        }

        if (IsRunning) Step();
    }

    private void Step()
    {
        if (!plugin.IsSaddlebagOpen)
        {
            Stop("Saddlebag closed.");
            return;
        }
        if (DateTime.UtcNow < nextStepAt) return;
        nextStepAt = DateTime.UtcNow.AddMilliseconds(Math.Max(150, plugin.Configuration.MoveDelayMs));

        var plan = Preview();
        if (plan.Moves.Count == 0)
        {
            Stop(plan.SkippedNoRoom > 0 ? "Done (saddlebag full)." : "Done.");
            return;
        }

        var move = plan.Moves[0];
        if (move == lastMove)
        {
            // The last move hasn't shown up yet. Never send it twice.
            if (++waits >= MaxWaitsForSameMove) Stop("A move didn't go through, stopped.");
            return;
        }

        if (moved >= budget)
        {
            Stop("Stopped after too many moves.");
            return;
        }

        if (!GameBags.StillMatches(move)) return; // bags changed under us; re-plan next tick

        GameBags.MoveItem(move);
        lastMove = move;
        waits = 0;
        moved++;
        Status = $"Stashing… {moved} moved, {plan.Moves.Count - 1} left.";
    }

    public void Dispose() => framework.Update -= OnUpdate;
}
