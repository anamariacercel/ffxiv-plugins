using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using LevelAdvisor.Core;
using SupplyAdvisor;

namespace LevelAdvisor;

/// <summary>
/// Takes you to a step's spot: puts the map flag on it and teleports to an
/// attuned aetheryte in its zone (the nearest one, or the one you pick).
/// Already in the zone, it only sets the flag.
/// </summary>
internal sealed class Navigator(LevelData data)
{
    private static readonly ConditionFlag[] Busy =
    [
        ConditionFlag.InCombat, ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95,
        ConditionFlag.Casting, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51,
        ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.OccupiedInEvent, ConditionFlag.OccupiedInQuestEvent,
        ConditionFlag.Crafting, ConditionFlag.ExecutingCraftingAction, ConditionFlag.Gathering, ConditionFlag.Fishing,
        ConditionFlag.WatchingCutscene, ConditionFlag.Occupied, ConditionFlag.Occupied30, ConditionFlag.Occupied33,
        ConditionFlag.Occupied38, ConditionFlag.Occupied39,
    ];

    /// <summary>What happened on the last button press, shown in the window.</summary>
    public string? Status { get; private set; }

    public bool Succeeded { get; private set; }

    /// <summary>Attuned aetherytes for the spot, nearest first.</summary>
    public List<uint> AetherytesFor(Node node) =>
        data.AetherytesFor(node.TerritoryId, node.X, node.Y, GameState.IsAetheryteUnlocked);

    public bool InZone(Node node) => Plugin.ClientState.TerritoryType == node.TerritoryId;

    /// <summary>Flags the spot and teleports there (to <paramref name="aetheryte"/>, else the nearest).</summary>
    public void Go(Node node, string what, uint? aetheryte = null)
    {
        Succeeded = false;
        var mapLink = Flag(node);
        var target = $"{what} at {node.Where} {node.Coords}".TrimEnd();

        if (InZone(node))
        {
            Status = $"You're in {node.Zone}: {(mapLink != null ? "flag set on" : "head to")} {node.Where}.";
            Succeeded = true;
            Announce(target, mapLink);
            return;
        }

        var to = aetheryte ?? AetherytesFor(node).FirstOrDefault();
        if (to == 0)
        {
            Status = $"No attuned aetheryte in {node.Zone}{(mapLink != null ? "; flag set" : "")}.";
            return;
        }
        Teleport(to, target, mapLink);
    }

    /// <summary>Teleports to your Grand Company's city to turn the mission in.</summary>
    public void GoTurnIn(uint grandCompany)
    {
        Succeeded = false;
        if (data.TurnIn(grandCompany) is not { } gc)
        {
            Status = "Join a Grand Company to take its missions.";
            return;
        }
        if (!GameState.IsAetheryteUnlocked(gc.Aetheryte))
        {
            Status = $"{data.AetheryteName(gc.Aetheryte)} isn't attuned.";
            return;
        }
        Teleport(gc.Aetheryte, $"turn in to {gc.Where}", null);
    }

    /// <summary>Puts the map flag on the spot; returns a chat map link, or null without coordinates.</summary>
    private SeString? Flag(Node node)
    {
        if (node.X is not { } x || node.Y is not { } y) return null;
        var mapId = data.MapOf(node.TerritoryId);
        if (mapId == 0) return null;
        var link = new MapLinkPayload(node.TerritoryId, mapId, x, y);
        GameActions.SetFlag(node.TerritoryId, mapId, new Vector3(link.RawX / 1000f, 0, link.RawY / 1000f));
        return SeString.CreateMapLink(node.TerritoryId, mapId, x, y);
    }

    private void Teleport(uint aetheryte, string target, SeString? mapLink)
    {
        if (Busy.Any(f => Plugin.Condition[f]))
        {
            Status = "Can't teleport right now (in combat, a duty, a cutscene, gathering or busy)" +
                     (mapLink != null ? "; flag set." : ".");
            return;
        }
        if (!GameActions.Teleport(aetheryte))
        {
            Status = $"The game refused the teleport to {data.AetheryteName(aetheryte)}.";
            return;
        }
        Status = $"Teleporting to {data.AetheryteName(aetheryte)}: {target}{(mapLink != null ? ", flag set" : "")}.";
        Succeeded = true;
        Announce(target, mapLink);
    }

    private static void Announce(string target, SeString? mapLink)
    {
        var message = new SeStringBuilder().AddText($"[Level Advisor] {target} ");
        if (mapLink != null) message.Append(mapLink);
        Plugin.Chat.Print(message.Build());
    }
}
