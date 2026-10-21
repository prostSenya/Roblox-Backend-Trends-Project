namespace Roblox.Trends.Domain.Analytics;

/// <summary>Accepted v7 aggregation over the complete captured membership, never a UI page.</summary>
public static class ProductAggregateCalculator
{
	public const int MaximumGames = 500;

	public static ProductAggregateResult Calculate(IReadOnlyList<ProductAggregateSample> games)
	{
		ArgumentNullException.ThrowIfNull(games);
		if (games.Count > MaximumGames || games.Any(game => game.UniverseId <= 0)
			|| games.Select(game => game.UniverseId).Distinct().Count() != games.Count)
		{
			throw new ArgumentException("A group must contain at most 500 distinct positive Universe IDs.", nameof(games));
		}
		var popularity = Score(games, game => game.PopularityScore);
		var growth = Score(games, game => game.GrowthScore);
		var opportunity = Score(games, game => game.OpportunityScore);
		var phaseCounts = games.GroupBy(game => game.Phase, StringComparer.Ordinal)
			.ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
		var known = games.Where(game => game.Phase is "emerging" or "growing" or "hot" or "stable" or "cooling").ToArray();
		List<string> reasons = [];
		string phase = "insufficient_history";
		if (known.Length < ProductAnalyticsPolicy.MinimumAggregateGames)
		{
			reasons.Add("phase_insufficient_games");
		}
		else if (Owners(known) < ProductAnalyticsPolicy.MinimumAggregateOwnerGroups)
		{
			reasons.Add("phase_insufficient_verified_owner_groups");
		}
		else
		{
			var majority = known.GroupBy(game => game.Phase, StringComparer.Ordinal)
				.OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).First();
			if (majority.Count() / (decimal)known.Length < ProductAnalyticsPolicy.AggregatePhaseShare)
			{
				reasons.Add("mixed_phases");
			}
			else if (majority.Key == "hot" && (growth.Value is not >= ProductAnalyticsPolicy.HotScoreThreshold
				|| popularity.Value is not >= ProductAnalyticsPolicy.HotScoreThreshold
				|| majority.Any(game => game.IndependentExternalConfirmation == false)))
			{
				reasons.Add("aggregate_hot_confirmation_or_scores_missing");
			}
			else
			{
				phase = majority.Key;
			}
		}
		reasons.Add("experimental_v7_not_calibrated");
		reasons.Add("overlapping_groups_are_not_unique_market_totals");
		return new(games.Count, Owners(games), popularity, growth, opportunity, phase, known.Length, phaseCounts, reasons);
	}

	private static ProductAggregateScore Score(IReadOnlyList<ProductAggregateSample> games, Func<ProductAggregateSample, decimal?> select)
	{
		var eligible = games.Where(game => select(game).HasValue).ToArray();
		decimal[] values = eligible.Select(game => select(game)!.Value).Order().ToArray();
		if (values.Any(value => value is < 0m or > 1m))
		{
			throw new ArgumentOutOfRangeException(nameof(games), "Product scores must be normalized to 0..1.");
		}
		int owners = Owners(eligible);
		decimal coverage = games.Count == 0 ? 0m : eligible.Length / (decimal)games.Count;
		string? missing = eligible.Length < ProductAnalyticsPolicy.MinimumAggregateGames ? "aggregate_insufficient_games"
			: owners < ProductAnalyticsPolicy.MinimumAggregateOwnerGroups ? "aggregate_insufficient_verified_owner_groups"
			: coverage < ProductAnalyticsPolicy.MinimumAggregateCoverage ? "aggregate_insufficient_coverage" : null;
		decimal? median = missing is not null ? null : values.Length % 2 == 1 ? values[values.Length / 2]
			: (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2m;
		return new(median, eligible.Length, owners, coverage, missing);
	}

	private static int Owners(IEnumerable<ProductAggregateSample> games) => games.Select(game => game.OwnerGroup)
		.Where(owner => string.IsNullOrWhiteSpace(owner) == false).Distinct(StringComparer.Ordinal).Count();
}
