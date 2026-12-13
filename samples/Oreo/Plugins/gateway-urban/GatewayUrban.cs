using CnCNetClient.Plugin.Abstractions;
using CnCNetClient.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GatewayUrban;

public sealed class Plugin : ICncNetPlugin
{
    public string Id => "gateway-urban";
    public string Name => "Gateway Urban";
    public int ApiVersion => 1;
    public void RegisterServices(IPluginContext context) =>
        context.Services.AddSingleton<GameLauncherBase, UrbanTerrain>();
    public void RegisterUi(IPluginUiRegistrar ui) {}
}

public sealed class UrbanTerrain() : Oreo.MissionTerrain("GatewayUrban", "gw0001.dds", "urbanmd.ini", "gatewayurban") { }
