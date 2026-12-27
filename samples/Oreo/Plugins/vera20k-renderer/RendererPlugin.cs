using BlazorCncnetClient.Infrastructure;
using CnCNetClient.Plugin.Abstractions;
using CnCNetClient.Contracts;
using CnCNetClient.Core;
using CnCNetClient.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace Vera20k.Renderer;

public sealed class RendererPlugin : ICncNetPlugin
{
    public string Id => "vera20k-renderer";
    public string Name => "VERA20K Renderer";
    public int ApiVersion => 1;

    public void RegisterServices(IPluginContext context)
    {
        var directory = context.PluginDirectory;
        context.Services.AddSingleton(_ => new RendererProfile(directory));
        context.Services.AddScoped<ClientSettingsDraft>();
        if (OperatingSystem.IsWindows())
            context.Services.AddScoped<ISettingsPageExtension>(sp => sp.GetRequiredService<ClientSettingsDraft>());
    }

    public void RegisterUi(IPluginUiRegistrar ui)
    {
        if (OperatingSystem.IsWindows())
        {
            ui.ContributeSlot("settings.option.renderer", typeof(RendererSetting));
            ui.ContributeSlot("page.settings.game", typeof(GamePreferences));
            ui.ContributeSlot("page.settings.display", typeof(DisplayPreferences));
            ui.ContributeSlot("settings.option.stopMusicOnMenu", typeof(GameMusicSetting));
            ui.ContributeSlot("page.settings.aside", typeof(SettingsCoordinator));
        }
    }

    public void Initialize(IServiceProvider services)
    {
        if (!OperatingSystem.IsWindows() || !ClientSettingsDraft.IsVeraGame(services.GetRequiredService<IClientConfiguration>()))
            return;

        var ini = UserINISettings.Instance;
        if (!string.IsNullOrWhiteSpace(ini.SettingsIni.FileName))
        {
            var saved = new IniFile(ini.SettingsIni.FileName, applyBaseIni: false);
            if (!saved.KeyExists(UserINISettings.AUDIO, "StopMusicOnMenu"))
                ini.StopMusicOnMenu.Value = false;
            if (!saved.KeyExists(UserINISettings.MULTIPLAYER, "AutomaticCnCNetLogin"))
                ini.AutomaticCnCNetLogin.Value = false;
        }

        var profile = services.GetRequiredService<RendererProfile>();
        if (profile.ReadSettings([("VERA", "Language", "\0")])["Language"] == "\0")
            profile.SaveSettings([("VERA", "Language", "zh-CN")]);
    }
}
