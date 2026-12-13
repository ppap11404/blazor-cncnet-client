using CnCNetClient.Plugin.Abstractions;
using CnCNetClient.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace MirageSlate;

public sealed class Plugin : ICncNetPlugin
{
    public string Id => "mirage-slate";
    public string Name => "Mirage Snow - Slate Pass";
    public int ApiVersion => 1;
    public void RegisterServices(IPluginContext context) =>
        context.Services.AddSingleton<GameLauncherBase, SlateTerrain>();
    public void RegisterUi(IPluginUiRegistrar ui) {}
}

public sealed class SlateTerrain() : Oreo.MissionTerrain("MirageSlate", "msdc02.dds", "snowmd.ini", "miragesnow") { }
