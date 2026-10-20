using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// On-demand read-only composition. No new storage, captures, Roblox HTTP or background jobs.
/// All inputs use one UTC anchor and the same metric/window; sources remain independently sampled.
/// </summary>
public sealed class PostgresTrendDiscoveryFeedReader(
	IEarlyTrendSignalReader signals,
	ITrendLifecycleStore lifecycle,
	IMechanicThemeCombinationReader combinations,
	TimeProvider clock) : ITrendDiscoveryFeedReader
{
	public async Task<TrendDiscoveryFeedReport> ReadAsync(string metric, int days, int historyDays,
		int limit, CancellationToken cancellationToken)
	{
		if (metric is not ("visits" or "ccu") || !GameGrowthPolicy.PeriodsInDays.Contains(days)
			|| historyDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays
			|| limit is < 1 or > TrendDiscoveryFeedPolicy.MaximumResults)
		{
			throw new ArgumentException("Invalid feed query.");
		}

		DateTime at = clock.GetUtcNow().UtcDateTime;
		// Validate source capacity before returning anything that could look like a complete ranking.
		MechanicThemeCombinationReport pairs = await combinations.ReadAsync(metric, days, at,
			TrendDiscoveryFeedPolicy.SourceResultLimit, cancellationToken);
		EarlySignalReport mechanicSignals = await signals.ReadAsync("mechanic", metric, days, at, cancellationToken);
		EarlySignalReport themeSignals = await signals.ReadAsync("theme", metric, days, at, cancellationToken);
		TrendLifecycleReport mechanicHistory = await lifecycle.ReadAsync("mechanic", metric, days,
			historyDays, cancellationToken);
		TrendLifecycleReport themeHistory = await lifecycle.ReadAsync("theme", metric, days,
			historyDays, cancellationToken);
		TrendOpportunityReport mechanicOpportunities = TrendOpportunityEvaluator.Build(mechanicSignals,
			mechanicHistory, at, TrendDiscoveryFeedPolicy.SourceResultLimit);
		TrendOpportunityReport themeOpportunities = TrendOpportunityEvaluator.Build(themeSignals,
			themeHistory, at, TrendDiscoveryFeedPolicy.SourceResultLimit);

		return TrendDiscoveryFeedEvaluator.Build(mechanicOpportunities, themeOpportunities,
			mechanicHistory, themeHistory, pairs, at, limit);
	}
}
