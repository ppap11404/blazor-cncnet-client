using CnCNetClient.Contracts;
using CnCNetClient.Plugin.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Oreo.Online;

public sealed class OnlinePlugin : ICncNetPlugin
{
    public string Id => "oreo-online";
    public string Name => "Oreo Online";
    public int ApiVersion => 3;
    public void RegisterServices(IPluginContext context) =>
        context.Services.AddScoped<IOnlineGameAdapter, OreoAdapter>();
    public void RegisterUi(IPluginUiRegistrar ui) { }
}

public sealed class OreoAdapter : IOnlineGameAdapter
{
    public string LocalGameId => "OREO";
    public bool FollowChannel(string game, bool alwaysEnabled, bool defaultDecision) =>
        alwaysEnabled || LocalGameId.Equals(game, StringComparison.OrdinalIgnoreCase);
    public bool AcceptRoom(string channel) => OreoTunnel.IsRoom(channel);
    public IOnlineRoomSession Open(IOnlineRoomHost host) => new OreoSession(host, OreoCheck.Probe);
}
