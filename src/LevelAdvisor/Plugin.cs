using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LevelAdvisor.Windows;
using SupplyAdvisor.Core;

namespace LevelAdvisor;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/leveling";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public Configuration Configuration { get; }
    internal LevelData Data { get; }
    internal MissionWatcher Missions { get; }
    internal ExpTracker Tracker { get; }
    internal PlanService Planner { get; }
    internal Navigator Navigator { get; }

    private readonly WindowSystem windows = new("LevelAdvisor");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Data = new LevelData(DataManager.Excel);
        Log.Information($"Level Advisor: {Data.Nodes.Count} gathering spots, level cap {Data.Exp.MaxLevel}.");
        Missions = new MissionWatcher(this);
        Tracker = new ExpTracker(this);
        Planner = new PlanService(this);
        Navigator = new Navigator(Data);

        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(this);
        windows.AddWindow(mainWindow);
        windows.AddWindow(configWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "The fastest way to level your gatherers from where you are. '/leveling config' for settings.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        windows.RemoveAllWindows();
        CommandManager.RemoveHandler(Command);
        Tracker.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("config", StringComparison.OrdinalIgnoreCase)) ToggleConfigUi();
        else ToggleMainUi();
    }

    public void ToggleMainUi() => mainWindow.Toggle();
    public void ToggleConfigUi() => configWindow.Toggle();

    public bool HasGatherBuddy => CommandManager.Commands.ContainsKey("/gather");

    /// <summary>Sends an item to GatherBuddy (/gather, /gatherfish), which finds the node and the bait.</summary>
    public bool TryGatherBuddy(string itemName, uint jobId)
    {
        var cmd = jobId == Jobs.Fisher ? "/gatherfish" : "/gather";
        return CommandManager.Commands.ContainsKey(cmd) && CommandManager.ProcessCommand($"{cmd} {itemName}");
    }
}
