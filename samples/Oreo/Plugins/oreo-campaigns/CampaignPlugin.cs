using CnCNetClient.Contracts;
using CnCNetClient.Core;
using CnCNetClient.Plugin.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Oreo.Campaigns;

public sealed class CampaignPlugin : ICncNetPlugin
{
    public string Id => "oreo-campaigns";
    public string Name => "Oreo 战役库";
    public int ApiVersion => 1;

    public void RegisterServices(IPluginContext context)
    {
        context.Services.AddScoped(sp =>
        {
            var config = sp.GetRequiredService<IClientConfiguration>();
            bool enabled = OperatingSystem.IsWindows()
                && string.Equals(config.LocalGame, "OREO", StringComparison.OrdinalIgnoreCase)
                && string.Equals(Path.GetFileName(config.GetGameExecutableName()), "Oreo.exe", StringComparison.OrdinalIgnoreCase);
            return new CampaignLibrary(ProgramConstants.GamePath, enabled);
        });
    }

    public void RegisterUi(IPluginUiRegistrar ui)
    {
        if (OperatingSystem.IsWindows())
            ui.ContributeSlot("page.campaign.aside", typeof(CampaignHub));
    }

    public void Initialize(IServiceProvider services) { }
}
