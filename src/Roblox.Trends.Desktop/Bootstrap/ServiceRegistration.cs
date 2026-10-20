using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Roblox.Trends.Desktop.Configuration;
using Roblox.Trends.Desktop.Networking;
using Roblox.Trends.Desktop.Presentation;
using Roblox.Trends.Desktop.Views;

namespace Roblox.Trends.Desktop.Bootstrap;

internal static class ServiceRegistration
{
    public const string BackendClientName = "Backend";

    public static IServiceCollection AddDesktop(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<BackendOptions>()
            .Bind(configuration.GetSection(BackendOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.ProfileName), "Backend:ProfileName is required.")
            .Validate(BackendOptions.HasValidAddress, "Backend:BaseUrl must be HTTPS or loopback HTTP, without credentials, query or fragment.")
            .Validate(options => options.TimeoutSeconds is >= 1 and <= 120, "Backend:TimeoutSeconds must be between 1 and 120.")
            .ValidateOnStart();

        services.AddHttpClient(BackendClientName, (provider, client) =>
        {
            BackendOptions options = provider.GetRequiredService<IOptions<BackendOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

        services.AddTransient<IBackendProbe, BackendProbe>();
        services.AddTransient<IBackendReadClient, BackendReadClient>();
        services.AddTransient<IDiscoveryCatalogClient, DiscoveryCatalogClient>();

        services.AddScoped<MainForm>();
        services.AddScoped<IMainView>(provider => provider.GetRequiredService<MainForm>());
        services.AddScoped<MainPresenter>();
        return services;
    }
}
