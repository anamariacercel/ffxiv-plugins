using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using SupplyAdvisor.Core;

namespace SupplyAdvisor;

/// <summary>Somewhere to get an item: a vendor or a monster, placed in a zone.</summary>
/// <param name="Who">The NPC or monster.</param>
/// <param name="What">"Guild Supplier", "Lv 24"...</param>
/// <param name="X">Map coordinates of the spot when known, else null.</param>
/// <param name="Area">For a monster placed from the Hunting Log: the area whose map label the spot is.</param>
/// <param name="Note">More about the spot, for tooltips: "biggest of 3 camps", "Hunting Log area".</param>
/// <param name="AetheryteId">The attuned aetheryte to teleport to; null when there is none.</param>
/// <param name="Problem">Why you can't go there now; null when you can.</param>
internal sealed record Destination(
    bool IsVendor,
    string Who,
    string What,
    Place? Place,
    float? X,
    float? Y,
    string? Area,
    string? Note,
    uint? AetheryteId,
    string? Problem)
{
    public bool HasSpot => X != null && Y != null;

    public bool CanGo => Problem == null;

    public string Zone => Place?.Zone is { Length: > 0 } z ? z : "unknown zone";

    /// <summary>" (24.8, 21.1)" for an exact spot, ", Bluefog (~22.7, 24.4)" for a Hunting Log area.</summary>
    public string Coords => X is { } x && Y is { } y
        ? Area is { Length: > 0 } area ? $", {area} (~{x:0.0}, {y:0.0})" : $" ({x:0.0}, {y:0.0})"
        : "";
}

/// <summary>
/// Turns an item's vendors and monsters into places to go, and takes you
/// there: teleports to the aetheryte nearest the spot and flags it.
/// </summary>
internal sealed class Travel(GameFacts facts, SightingService sightings, ICondition condition)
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

    /// <summary>What happened on the last Go, to show under the tab.</summary>
    public string? Status { get; private set; }

    public bool Succeeded { get; private set; }

    /// <summary>
    /// Every place to get the item, best first: vendors before monsters when
    /// it's sold, reachable before not, monsters with a known spot before
    /// those without, then the lowest-level monsters.
    /// </summary>
    public List<Destination> Destinations(ItemSources sources)
    {
        var list = new List<Destination>();
        foreach (var v in sources.Vendors)
            list.Add(Resolve(true, v.Name, v.Title, v.PlaceNameId, v.X, v.Y, null, null));
        foreach (var m in sources.Mobs.OrderBy(m => m.MinLevel))
        {
            var what = m.Level.Length > 0 ? $"Lv {m.Level}" : "";
            list.Add(Resolve(false, m.Name, what, m.PlaceNameId, null, null, m,
                m.QuestOnly ? "Only appears during a quest" : null));
        }
        // Stable: keeps the level order within each group.
        return list
            .OrderBy(d => d.CanGo ? 0 : 1)
            .ThenBy(d => d.IsVendor ? 0 : 1)
            .ThenBy(d => d.HasSpot ? 0 : 1)
            .ToList();
    }

    private Destination Resolve(bool vendor, string who, string what, uint placeNameId, float? x, float? y,
        MobSource? mob, string? problem)
    {
        var place = facts.PlaceFor(placeNameId);
        string? area = null;
        string? note = null;
        uint? aetheryte = null;

        if (mob != null && place != null)
        {
            // Where players saw it: the biggest camp in its zone. Else the Hunting Log's area.
            if (sightings.For(mob.NameId) is { } seen &&
                SpawnAreas.Best(seen, place.PlaceNameId, place.MapId) is { } camp)
            {
                (x, y) = (camp.X, camp.Y);
                if (camp.MapId != place.MapId) place = place with { MapId = camp.MapId };
                note = camp.Groups > 1
                    ? $"biggest of {camp.Groups} camps in the zone ({camp.Count} sightings)"
                    : $"{camp.Count} sighting{(camp.Count == 1 ? "" : "s")}";
            }
            else if (facts.HuntingLogSpot(mob.NameId, place) is { } spot)
            {
                (area, x, y) = (spot.Area, spot.X, spot.Y);
                note = sightings.Loading ? "Hunting Log area, spawn data still loading" : "Hunting Log area only, no sightings";
            }
            else
            {
                note = sightings.Loading ? "spawn data still loading" : "no known spot in the zone";
            }
        }

        if (problem != null) { }
        else if (place == null) problem = "Zone not known";
        else if (place.InDuty) problem = "Only inside a duty";
        else
        {
            aetheryte = facts.AetheryteFor(place.TerritoryId, x, y, GameState.IsAetheryteUnlocked);
            if (aetheryte == null && Plugin.ClientState.TerritoryType != place.TerritoryId)
                problem = facts.Access(place.TerritoryId, GameState.IsAetheryteUnlocked) == ZoneAccess.Locked
                    ? "No aetheryte attuned there yet"
                    : "No aetheryte to teleport to";
        }
        return new Destination(vendor, who, what, place, x, y, area, note, aetheryte, problem);
    }

    /// <summary>Flags the spot on the map and teleports there, unless you're already in that zone.</summary>
    public void Go(string itemName, Destination d)
    {
        Succeeded = false;
        if (!d.CanGo || d.Place is not { } place)
        {
            Status = $"Can't go to {d.Who}: {d.Problem}.";
            return;
        }

        var flagged = false;
        SeString? mapLink = null;
        if (d.X is { } x && d.Y is { } y)
        {
            var link = new MapLinkPayload(place.TerritoryId, place.MapId, x, y);
            GameActions.SetFlag(place.TerritoryId, place.MapId, new Vector3(link.RawX / 1000f, 0, link.RawY / 1000f));
            mapLink = SeString.CreateMapLink(place.TerritoryId, place.MapId, x, y);
            flagged = true;
        }

        var target = $"{d.Who}{(d.What.Length > 0 ? $" ({d.What})" : "")} in {d.Zone}{d.Coords}";
        if (Plugin.ClientState.TerritoryType == place.TerritoryId)
        {
            Status = $"You're already in {d.Zone}: {(flagged ? "flag set on" : "look for")} {target}.";
            Succeeded = true;
            Announce(itemName, target, mapLink);
            return;
        }

        if (Busy.Any(f => condition[f]))
        {
            Status = "Can't teleport right now (in combat, a duty, a cutscene or busy).";
            return;
        }

        if (d.AetheryteId is not { } aetheryte || !GameActions.Teleport(aetheryte))
        {
            Status = $"The game refused the teleport to {d.Zone}.";
            return;
        }

        Status = $"Teleporting to {facts.AetheryteName(aetheryte)} for {target}{(flagged ? ", flag set" : "")}.";
        Succeeded = true;
        Announce(itemName, target, mapLink);
    }

    private static void Announce(string itemName, string target, SeString? mapLink)
    {
        var message = new SeStringBuilder().AddText($"[Supply Advisor] {itemName}: {target} ");
        if (mapLink != null) message.Append(mapLink);
        Plugin.Chat.Print(message.Build());
    }
}
