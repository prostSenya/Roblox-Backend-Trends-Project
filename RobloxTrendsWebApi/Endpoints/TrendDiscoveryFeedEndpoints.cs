using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class TrendDiscoveryFeedEndpoints
{
	public static IEndpointRouteBuilder MapTrendDiscoveryFeedEndpoints(this IEndpointRouteBuilder app)
	{
		app.MapGet("/api/v1/roblox/trend-discovery-feed", ReadAsync)
			.WithTags("Roblox trend discovery feed (experimental, read-only)")
			.Produces<TrendDiscoveryFeedReport>()
			.ProducesValidationProblem()
			.ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> ReadAsync(string? metric, int? days, int? historyDays,
		int? limit, IServiceProvider provider, CancellationToken cancellationToken)
	{
		string selectedMetric = metric ?? "visits";
		int selectedDays = days ?? 3;
		int selectedHistoryDays = historyDays ?? TrendDiscoveryFeedPolicy.DefaultHistoryDays;
		int selectedLimit = limit ?? TrendDiscoveryFeedPolicy.DefaultResults;
		if (selectedMetric is not ("visits" or "ccu")
			|| !GameGrowthPolicy.PeriodsInDays.Contains(selectedDays)
			|| selectedHistoryDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays
			|| selectedLimit is < 1 or > TrendDiscoveryFeedPolicy.MaximumResults)
		{
			return BackendHttpResults.Invalid("trendDiscoveryFeed",
				"Use metric=visits|ccu, days=1|3|7, historyDays=1..45 and limit=1..100.");
		}

		ITrendDiscoveryFeedReader? reader = provider.GetService<ITrendDiscoveryFeedReader>();
		return reader is null ? BackendHttpResults.Unavailable("trend_discovery_feed_not_configured")
			: Results.Ok(await reader.ReadAsync(selectedMetric, selectedDays,
				selectedHistoryDays, selectedLimit, cancellationToken));
	}
}
