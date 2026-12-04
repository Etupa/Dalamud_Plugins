using System;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace FrenchNPC;

public sealed class Plugin : IDalamudPlugin
{
    private const string PrimaryCommand = "/fnpc";
    private const string AliasCommand = "/frenchnpc";

    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider GameInterop { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    private readonly Configuration config;
    private readonly DialogueIndex index;
    private readonly DialogueHooks hooks;
    private readonly WindowSystem windowSystem = new("FrenchNPC");
    private readonly PluginWindow mainWindow;

    public Plugin()
    {
        config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        index = new DialogueIndex(DataManager, Log);
        hooks = new DialogueHooks(index, config, GameInterop, AddonLifecycle, Log);
        mainWindow = new PluginWindow(config, index, hooks);

        windowSystem.AddWindow(mainWindow);

        PluginInterface.UiBuilder.Draw += DrawUi;
        PluginInterface.UiBuilder.OpenConfigUi += OpenMainUi;
        PluginInterface.UiBuilder.OpenMainUi += OpenMainUi;

        var cmdInfo = new CommandInfo(OnCommand)
        {
            HelpMessage = "Open FrenchNPC settings, or use '/fnpc on|off|toggle' to switch NPC dialogue language.",
        };
        CommandManager.AddHandler(PrimaryCommand, cmdInfo);
        CommandManager.AddHandler(AliasCommand, cmdInfo);
    }

    private void DrawUi() => windowSystem.Draw();

    private void OpenMainUi() => mainWindow.IsOpen = true;

    private void OnCommand(string command, string args)
    {
        var arg = args.Trim().ToLowerInvariant();
        switch (arg)
        {
            case "on":
                SetEnabled(true);
                break;
            case "off":
                SetEnabled(false);
                break;
            case "toggle":
                SetEnabled(!config.Enabled);
                break;
            default:
                mainWindow.IsOpen = !mainWindow.IsOpen;
                break;
        }
    }

    private void SetEnabled(bool enabled)
    {
        config.Enabled = enabled;
        config.Save();
        ChatGui.Print(enabled
            ? "[FrenchNPC] NPC dialogue switched to French."
            : "[FrenchNPC] NPC dialogue switched back to English.");
    }

    public void Dispose()
    {
        CommandManager.RemoveHandler(PrimaryCommand);
        CommandManager.RemoveHandler(AliasCommand);

        PluginInterface.UiBuilder.Draw -= DrawUi;
        PluginInterface.UiBuilder.OpenConfigUi -= OpenMainUi;
        PluginInterface.UiBuilder.OpenMainUi -= OpenMainUi;

        windowSystem.RemoveAllWindows();
        mainWindow.Dispose();
        hooks.Dispose();
        index.Dispose();
    }
}
