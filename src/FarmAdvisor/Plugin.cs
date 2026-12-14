using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FarmAdvisor.Core;
using FarmAdvisor.Windows;
using Lumina.Excel.Sheets;

namespace FarmAdvisor;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/farm";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    // ClassJob rows for the Disciples of the Land.
    private static readonly IReadOnlyDictionary<GatherJob, uint> ClassJobRows = new Dictionary<GatherJob, uint>
    {
        [GatherJob.Miner] = 16,
        [GatherJob.Botanist] = 17,
        [GatherJob.Fisher] = 18,
    };

    public Configuration Configuration { get; }
    public IReadOnlyList<GatherableItem> Catalog { get; }
    public MarketService Market { get; }

    private readonly WindowSystem windows = new("FarmAdvisor");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Catalog = GatherCatalog.Build(DataManager);
        Log.Information($"Farm Advisor: {Catalog.Count} marketable gatherables loaded.");
        Market = new MarketService();

        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(Configuration);
        windows.AddWindow(mainWindow);
        windows.AddWindow(configWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "Show what to gather for gil at your levels. '/farm config' for settings.",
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
        Market.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        if (args.Trim().Equals("config", StringComparison.OrdinalIgnoreCase)) ToggleConfigUi();
        else ToggleMainUi();
    }

    public void ToggleMainUi() => mainWindow.Toggle();
    public void ToggleConfigUi() => configWindow.Toggle();

    /// <summary>Current Miner/Botanist/Fisher levels; empty when logged out.</summary>
    public Dictionary<GatherJob, int> ReadLevels()
    {
        var levels = new Dictionary<GatherJob, int>();
        if (!PlayerState.IsLoaded) return levels;
        var classJobs = DataManager.GetExcelSheet<ClassJob>();
        foreach (var (job, row) in ClassJobRows)
        {
            if (!classJobs.TryGetRow(row, out var classJob)) continue;
            var level = (int)PlayerState.GetClassJobLevel(classJob);
            if (level > 0) levels[job] = level;
        }
        return levels;
    }

    /// <summary>The world to price against, and its id (null when typed in by hand).</summary>
    public (string Name, uint? Id)? SellWorld()
    {
        if (!string.IsNullOrWhiteSpace(Configuration.WorldOverride))
            return (Configuration.WorldOverride.Trim(), null);
        if (!PlayerState.IsLoaded || PlayerState.HomeWorld.ValueNullable is not { } world) return null;
        return (world.Name.ExtractText(), world.RowId);
    }

    /// <summary>
    /// Sends the item to GatherBuddy (/gather, /gatherfish) if it is installed,
    /// which marks the node on the map and can teleport you to it.
    /// </summary>
    public bool TryGatherBuddy(GatherableItem item)
    {
        var cmd = item.Job == GatherJob.Fisher ? "/gatherfish" : "/gather";
        if (!CommandManager.Commands.ContainsKey(cmd)) return false;
        return CommandManager.ProcessCommand($"{cmd} {item.Name}");
    }

    public bool HasGatherBuddy => CommandManager.Commands.ContainsKey("/gather");
}
