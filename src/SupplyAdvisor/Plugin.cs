using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using SupplyAdvisor.Core;
using SupplyAdvisor.Windows;

namespace SupplyAdvisor;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/gcsupply";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;

    public Configuration Configuration { get; }
    internal GameFacts Facts { get; }
    internal MissionService Missions { get; }
    internal CraftLauncher Launcher { get; }
    internal SourceService Sources { get; }
    internal SightingService Sightings { get; }
    internal Travel Travel { get; }
    internal ItemLocator Locator { get; }

    private readonly ItemMenu itemMenu;
    private readonly TooltipBox tooltipBox;

    private readonly WindowSystem windows = new("SupplyAdvisor");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Facts = new GameFacts(DataManager.Excel);
        Log.Information($"Supply Advisor: {Facts.RecipeCount} recipes, {Facts.GatherableCount} gatherable items loaded.");
        Missions = new MissionService(Framework, this);
        Launcher = new CraftLauncher(Framework, Condition);
        Sources = new SourceService();
        Sightings = new SightingService(PluginInterface.GetPluginConfigDirectory());
        Travel = new Travel(Facts, Sightings, Condition);
        Locator = new ItemLocator(this);
        itemMenu = new ItemMenu(ContextMenu, this);
        tooltipBox = new TooltipBox(this, GameGui);

        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(configWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "What to gather for today's Grand Company supply and provisioning missions. '/gcsupply config' for settings.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.Draw += tooltipBox.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.Draw -= tooltipBox.Draw;
        itemMenu.Dispose();
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        windows.RemoveAllWindows();
        CommandManager.RemoveHandler(Command);
        Missions.Dispose();
        Launcher.Dispose();
        Sources.Dispose();
        Sightings.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
                ToggleConfigUi();
                break;
            case "debug":
                Debug();
                break;
            default:
                ToggleMainUi();
                break;
        }
    }

    public void ToggleMainUi() => mainWindow.Toggle();
    public void ToggleConfigUi() => configWindow.Toggle();

    /// <summary>Crafter and gatherer levels; jobs you haven't unlocked are left out.</summary>
    public Dictionary<uint, int> ReadLevels()
    {
        var levels = new Dictionary<uint, int>();
        if (!PlayerState.IsLoaded) return levels;
        var classJobs = DataManager.GetExcelSheet<ClassJob>();
        foreach (var jobId in Jobs.DisplayOrder)
        {
            if (!classJobs.TryGetRow(jobId, out var classJob)) continue;
            var level = (int)PlayerState.GetClassJobLevel(classJob);
            if (level > 0) levels[jobId] = level;
        }
        return levels;
    }

    /// <summary>
    /// Sends the item to GatherBuddy (/gather, /gatherfish) if it is installed,
    /// which marks the node on the map and can teleport you to it.
    /// </summary>
    public bool TryGatherBuddy(string itemName, uint jobId)
    {
        var cmd = jobId == Jobs.Fisher ? "/gatherfish" : "/gather";
        if (!CommandManager.Commands.ContainsKey(cmd)) return false;
        return CommandManager.ProcessCommand($"{cmd} {itemName}");
    }

    public bool HasGatherBuddy => CommandManager.Commands.ContainsKey("/gather");

    /// <summary>
    /// Writes what the plugin can see of the supply windows to the log
    /// (/xllog), to check the mission reading against the game.
    /// </summary>
    private void Debug()
    {
        Log.Information($"[debug] Levels: {string.Join(", ", ReadLevels().Select(kv => $"{Jobs.Abbrev(kv.Key)} {kv.Value}"))}");
        var supply = GameState.SupplyWindowItems();
        Log.Information(supply is null
            ? "[debug] Grand Company supply window: not open."
            : $"[debug] Grand Company supply window: {string.Join(", ", supply.Select(s => $"{Facts.NameOf(s.ItemId)} ({s.ItemId}) x{s.Quantity}{(s.Provisioning ? " prov" : "")}"))}");

        var texts = GameState.TimersDetailTexts();
        if (texts is null)
        {
            Log.Information("[debug] Timers detail window: not open.");
        }
        else
        {
            Log.Information($"[debug] Timers detail window: {texts.Count} strings");
            foreach (var t in texts) Log.Information($"[debug]   {t}");
            var matched = Facts.Duties.MatchInText(texts, Missions.Levels, Facts.NameOf);
            Log.Information($"[debug] Matched: {string.Join(", ", matched.Select(m => $"{Jobs.Abbrev(m.JobId)} {Facts.NameOf(m.ItemId)} x{m.Quantity}"))}");
        }
        Chat.Print("[Supply Advisor] Wrote what the supply and Timers windows show to the log (/xllog).");
    }
}
