using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Adapters.TikTok;
using Roblox.Trends.Adapters.Wordstat;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Search;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Sources;

public static class SourceRegistration
{
	public static IServiceCollection AddTrendSources(this IServiceCollection services, IConfiguration configuration)
	{
		services.TryAddSingleton(TimeProvider.System);
		services.TryAddSingleton<IGoogleTrendsCsvParser, GoogleTrendsCsvParser>();
		// Disabled until local acceptance. When enabled BOTH Roblox HTTP clients use the exact
        // same PostgreSQL route/scope across processes, including retry attempts.
        bool sharedBudgetEnabled = configuration.GetValue<bool>("Roblox:SharedBudget:Enabled");
        services.AddTransient<RobloxSharedBudgetHandler>();
        var gamesClient = services.AddHttpClient<RobloxSourceAdapter>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        if (sharedBudgetEnabled) gamesClient.AddHttpMessageHandler<RobloxSharedBudgetHandler>();
		// Always enforce the PostgreSQL-wide budget for explicitly invoked discovery HTTP;
		// unlike legacy Charts clients, discovery may never run unbudgeted.
		services.AddSingleton<RobloxDiscoveryPageAdapter>();
		services.AddHttpClient<RobloxDiscoveryLivePageClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
			{
				AllowAutoRedirect = false, UseCookies = false
			})
			.AddHttpMessageHandler<RobloxSharedBudgetHandler>();
        // Separate and explicitly invoked only by discovery_once; two GETs per retained creator
        // (first creator page + independent games metadata identity verification).
        services.AddHttpClient<RobloxCreatorGamesLivePageClient>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
            {
                AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false
            })
            .AddHttpMessageHandler<RobloxSharedBudgetHandler>();
		services.AddScoped<ITrendSourceAdapter>(provider => provider.GetRequiredService<RobloxSourceAdapter>());
		services.AddScoped<IUniverseScanSource>(provider => provider.GetRequiredService<RobloxSourceAdapter>());
		services.TryAddSingleton<RobloxChartsThrottleState>();
		services.AddTransient<RobloxChartsRateLimitHandler>();
		var chartsClient = services.AddHttpClient<RobloxChartsSourceAdapter>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
            .AddHttpMessageHandler<RobloxChartsRateLimitHandler>();
        if (sharedBudgetEnabled) chartsClient.AddHttpMessageHandler<RobloxSharedBudgetHandler>();
		services.AddScoped<IRobloxChartsSource>(provider => provider.GetRequiredService<RobloxChartsSourceAdapter>());
		services.AddHttpClient("YouTube", client => client.Timeout = Timeout.InfiniteTimeSpan)
			.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
			.RedactLoggedHeaders(["X-Goog-Api-Key"])
			.AddTypedClient<YouTubeSourceAdapter>((client, provider) => new YouTubeSourceAdapter(
				client, provider.GetRequiredService<TimeProvider>(), configuration["Sources:YouTube:ApiKey"]));
		services.AddScoped<ITrendSourceAdapter>(provider => provider.GetRequiredService<YouTubeSourceAdapter>());
		services.AddSingleton<ITrendSourceAdapter, TikTokSourceAdapter>();
		services.AddSingleton<ITrendSourceAdapter, GoogleTrendsSourceAdapter>();
		services.AddSingleton<ITrendSourceAdapter, WordstatSourceAdapter>();
		return services;
	}

	public static IReadOnlyList<SourceCapabilityDto> GetCapabilities(IConfiguration configuration) =>
	[
		new("roblox", "available", "explicit_universe_ids_current_observations"),
		new("youtube", string.IsNullOrWhiteSpace(configuration["Sources:YouTube:ApiKey"]) ? "unavailable" : "available",
			string.IsNullOrWhiteSpace(configuration["Sources:YouTube:ApiKey"])
				? "credentials_not_configured" : "explicit_video_ids_and_search_current_observations"),
		new("tiktok", "manual", "permitted_automatic_access_not_configured"),
		new("google_trends", "manual", "permitted_automatic_access_not_configured"),
		new("wordstat", "manual", "permitted_automatic_access_not_configured")
	];
}
