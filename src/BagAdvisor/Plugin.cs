using BagAdvisor.Core;
using BagAdvisor.Windows;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace BagAdvisor;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = "/bags";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public Configuration Configuration { get; }
    internal ItemDatabase Items { get; }
    public PriceService Prices { get; }
    internal StashRunner Stash { get; }
    internal AdviceService Advice { get; }

    private readonly WindowSystem windows = new("BagAdvisor");
    private readonly MainWindow mainWindow;
    private readonly ConfigWindow configWindow;
    private readonly TooltipOverlay tooltip;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Items = new ItemDatabase(DataManager);
        Prices = new PriceService();
        Stash = new StashRunner(Framework, this);
        Advice = new AdviceService(Framework, this);
        tooltip = new TooltipOverlay(this);

        mainWindow = new MainWindow(this);
        configWindow = new ConfigWindow(Configuration);
        windows.AddWindow(mainWindow);
        windows.AddWindow(configWindow);

        CommandManager.AddHandler(Command, new CommandInfo(OnCommand)
        {
            HelpMessage = "What to sell, turn in or toss. '/bags stash' moves duplicates to the open saddlebag, '/bags config' for settings.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.Draw += tooltip.Draw;
        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUi;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.Draw -= tooltip.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUi;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUi;
        windows.RemoveAllWindows();
        CommandManager.RemoveHandler(Command);
        Stash.Dispose();
        Advice.Dispose();
        Prices.Dispose();
    }

    private void OnCommand(string command, string args)
    {
        switch (args.Trim().ToLowerInvariant())
        {
            case "config":
                ToggleConfigUi();
                break;
            case "debug":
                tooltip.Debug = !tooltip.Debug;
                Chat.Print(tooltip.Debug
                    ? "[Bag Advisor] Tooltip debug on: hover items and a line appears here for each one. '/bags debug' again to stop."
                    : "[Bag Advisor] Tooltip debug off.");
                break;
            case "stash":
                Stash.Start();
                if (!Stash.IsRunning && Stash.Status is { } s) Chat.Print($"[Bag Advisor] {s}");
                break;
            default:
                ToggleMainUi();
                break;
        }
    }

    public void ToggleMainUi() => mainWindow.Toggle();
    public void ToggleConfigUi() => configWindow.Toggle();

    public bool IsLoggedIn => PlayerState.IsLoaded;

    public bool IsSaddlebagOpen => GameGui.GetAddonByName(GameBags.SaddlebagAddon) is { IsNull: false, IsVisible: true };

    /// <summary>The world to price against, and its id (null when typed in by hand).</summary>
    public (string Name, uint? Id)? SellWorld()
    {
        if (!string.IsNullOrWhiteSpace(Configuration.WorldOverride))
            return (Configuration.WorldOverride.Trim(), null);
        if (!PlayerState.IsLoaded || PlayerState.HomeWorld.ValueNullable is not { } world) return null;
        return (world.Name.ExtractText(), world.RowId);
    }

    /// <summary>Runs the game's /itemsort for a target with the configured conditions.</summary>
    public string? Sort(string target)
    {
        if (target == "rightsaddlebag" && !GameBags.HasPremiumSaddlebag())
            return "The premium saddlebag needs the companion subscription.";
        var conditions = ItemSort.ParseConditions(Configuration.SortConditionFor(target), out var error);
        if (conditions is null) return $"Sort settings for {target}: {error}";
        foreach (var cmd in ItemSort.Commands(target, conditions))
            GameBags.SendGameCommand(cmd);
        return null;
    }
}
