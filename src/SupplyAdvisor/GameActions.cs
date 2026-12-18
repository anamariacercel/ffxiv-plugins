using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace SupplyAdvisor;

/// <summary>
/// The only things the plugin does in the game: change gearset, open or close
/// the crafting log, teleport and place a map flag, each on a button press.
/// Call only from the framework (UI or update) thread.
/// </summary>
internal static unsafe class GameActions
{
    /// <summary>The first gearset for a job, or null when you have none.</summary>
    public static int? GearsetFor(uint jobId)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null) return null;
        for (var i = 0; i < 100; i++)
        {
            if (!module->IsValidGearset(i)) continue;
            var entry = module->GetGearset(i);
            if (entry != null && entry->ClassJob == jobId) return i;
        }
        return null;
    }

    /// <summary>Asks the game to equip a gearset, as /gearset change does. Returns the game's result code.</summary>
    public static int EquipGearset(int gearsetId)
    {
        var module = RaptureGearsetModule.Instance();
        return module == null ? -1 : module->EquipGearset(gearsetId, 0);
    }

    /// <summary>Opens the crafting log on a recipe, switching its job tab.</summary>
    public static void OpenRecipe(uint recipeId)
    {
        var agent = AgentRecipeNote.Instance();
        if (agent != null) agent->OpenRecipeByRecipeId(recipeId);
    }

    /// <summary>Closes the crafting log: the game won't change job while it's open.</summary>
    public static void CloseRecipeLog()
    {
        var agent = AgentRecipeNote.Instance();
        if (agent != null) agent->Hide();
    }

    /// <summary>Starts a teleport to an attuned aetheryte, as the Teleport window does (it costs gil).</summary>
    public static bool Teleport(uint aetheryteId)
    {
        var telepo = Telepo.Instance();
        return telepo != null && telepo->Teleport(aetheryteId, 0);
    }

    /// <summary>Puts the map flag on a spot, given in world coordinates (Y unused).</summary>
    public static void SetFlag(uint territoryId, uint mapId, Vector3 worldPosition)
    {
        var agent = AgentMap.Instance();
        if (agent != null) agent->SetFlagMapMarker(territoryId, mapId, worldPosition);
    }
}
