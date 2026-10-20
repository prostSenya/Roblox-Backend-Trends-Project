using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

/// <summary>Research-only co-occurrence analysis; no causal claim, forecast or Opportunity Score.</summary>
public static class MechanicThemeCombinationPolicy
{
	public const string Version = "roblox-mechanic-theme-pairs-v1-draft";
	public const int MaximumPairs = 3000;
	public const int MaximumResults = 100;
	public const int DefaultResults = 50;
	public const int MinimumEligibleGames = 3;
	public const int MinimumComparatorEligibleGames = 3;
	public const int MinimumRisingGames = 3;
	public const int MinimumRecentGames = 2;
	public const int MinimumDeveloperDisplayNames = 2;
	public const decimal MaximumTopPositiveShare = 75m;
	public const int RecentDays = 14;
	public const int ExampleIdsPerPair = 5;
}

public sealed record MechanicThemeGame(long UniverseId, string? DeveloperName,
	DateTime? CreatedAtUtc, GrowthWindow? Window);

public sealed record MechanicThemePairInput(string Mechanic, string Theme,
	IReadOnlyList<MechanicThemeGame> Joint,
	IReadOnlyList<MechanicThemeGame> MechanicWithoutTheme,
	IReadOnlyList<MechanicThemeGame> ThemeWithoutMechanic);

public sealed record MechanicThemeCombination(
	string Mechanic,
	string Theme,
	string Status,
	LabelTrendAggregate Joint,
	LabelTrendAggregate MechanicOnlyBaseline,
	LabelTrendAggregate ThemeOnlyBaseline,
	int RecentGames,
	int RisingDeveloperDisplayNames,
	decimal? LargestPositiveGrowthSharePercent,
	decimal? MedianPercentAboveMechanicOnly,
	decimal? MedianPercentAboveThemeOnly,
	string RelativeComparisonStatus,
	IReadOnlyList<long> ExampleUniverseIds,
	IReadOnlyList<string> Evidence,
	IReadOnlyList<string> BlockingReasons,
	IReadOnlyList<string> Cautions);

public sealed record MechanicThemeCombinationReport(
	string Status,
	string Metric,
	string Unit,
	int Days,
	DateTime AsOfUtc,
	string PolicyVersion,
	string GrowthPolicyVersion,
	string MembershipScope,
	int? CatalogGames,
	int? GamesWithBothLabelTypes,
	int TotalPairs,
	int ReturnedPairs,
	bool Truncated,
	IReadOnlyList<MechanicThemeCombination> Combinations,
	IReadOnlyList<string> Cautions);

public interface IMechanicThemeCombinationReader
{
	Task<MechanicThemeCombinationReport> ReadAsync(string metric, int days, DateTime asOfUtc,
		int limit, CancellationToken cancellationToken);
}

/// <summary>Pure evaluation of a joint cohort against two EXCLUSIVE, not overlapping, baselines.</summary>
public static class MechanicThemeCombinationEvaluator
{
	public static MechanicThemeCombination Evaluate(MechanicThemePairInput pair, string metric, DateTime asOfUtc)
	{
		ArgumentNullException.ThrowIfNull(pair);
		if (metric is not ("visits" or "ccu") || asOfUtc.Kind != DateTimeKind.Utc)
		{
			throw new ArgumentException("Expected a supported metric and UTC anchor.");
		}

		LabelTrendAggregate joint = LabelTrendAggregator.Summarize(pair.Joint.Select(game => game.Window), metric);
		LabelTrendAggregate mechanicOnly = LabelTrendAggregator.Summarize(
			pair.MechanicWithoutTheme.Select(game => game.Window), metric);
		LabelTrendAggregate themeOnly = LabelTrendAggregator.Summarize(
			pair.ThemeWithoutMechanic.Select(game => game.Window), metric);
		int recent = pair.Joint.Count(game => game.CreatedAtUtc is DateTime created
			&& created <= asOfUtc && created >= asOfUtc.AddDays(-MechanicThemeCombinationPolicy.RecentDays));
		var rising = pair.Joint.Where(game => game.Window?.Status == "complete"
			&& game.Window.Change?.Difference > 0).ToArray();
		int differentNames = rising.Select(game => game.DeveloperName?.Trim())
			.Where(name => !string.IsNullOrWhiteSpace(name))
			.Distinct(StringComparer.OrdinalIgnoreCase).Count();
		decimal? share = PositiveShare(rising);
		bool comparable = mechanicOnly.MetricEligibleGames >= MechanicThemeCombinationPolicy.MinimumComparatorEligibleGames
			&& themeOnly.MetricEligibleGames >= MechanicThemeCombinationPolicy.MinimumComparatorEligibleGames
			&& mechanicOnly.PercentEligibleGames >= MechanicThemeCombinationPolicy.MinimumComparatorEligibleGames
			&& themeOnly.PercentEligibleGames >= MechanicThemeCombinationPolicy.MinimumComparatorEligibleGames
			&& joint.PercentEligibleGames >= MechanicThemeCombinationPolicy.MinimumEligibleGames
			&& joint.PercentMedian is not null && mechanicOnly.PercentMedian is not null
			&& themeOnly.PercentMedian is not null;
		decimal? mechanicEdge = comparable ? joint.PercentMedian - mechanicOnly.PercentMedian : null;
		decimal? themeEdge = comparable ? joint.PercentMedian - themeOnly.PercentMedian : null;
		string comparison = comparable ? "comparable_exclusive_baselines" : "insufficient_exclusive_baselines";

		bool coverage = joint.TotalGames >= MechanicThemeCombinationPolicy.MinimumEligibleGames
			&& joint.MetricEligibleGames >= MechanicThemeCombinationPolicy.MinimumEligibleGames
			&& joint.MetricEligibleGames * 2 >= joint.TotalGames;
		bool breadth = joint.RisingGames >= MechanicThemeCombinationPolicy.MinimumRisingGames
			&& joint.RisingGames * 5 >= joint.MetricEligibleGames * 3;
		bool nonConcentrated = share is <= MechanicThemeCombinationPolicy.MaximumTopPositiveShare;
		bool plausible = coverage && breadth && recent >= MechanicThemeCombinationPolicy.MinimumRecentGames
			&& differentNames >= MechanicThemeCombinationPolicy.MinimumDeveloperDisplayNames
			&& nonConcentrated && joint.PercentMedian is > 0;
		bool outperform = mechanicEdge is > 0 && themeEdge is > 0;
		string status = !coverage ? "insufficient_evidence"
			: plausible && outperform ? "research_candidate"
			: (joint.RisingGames >= 2 && joint.PercentMedian is > 0) ? "watch" : "no_signal";

		var evidence = new List<string>();
		var blockers = new List<string>();
		var cautions = new List<string> { "cooccurrence_is_not_causation", "current_membership_not_historical" ,
			"developer_independence_from_display_names_only", "uncalibrated_roblox_only_heuristic" };
		if (coverage) evidence.Add("sufficient_joint_windows");
		else blockers.Add("joint_sample_or_coverage_insufficient");
		if (breadth) evidence.Add("multiple_joint_games_rising");
		else blockers.Add("joint_growth_not_broad_enough");
		if (recent >= MechanicThemeCombinationPolicy.MinimumRecentGames) evidence.Add("recent_joint_games");
		else blockers.Add("too_few_recent_joint_games");
		if (differentNames >= MechanicThemeCombinationPolicy.MinimumDeveloperDisplayNames)
			evidence.Add("multiple_rising_developer_display_names");
		else blockers.Add("developer_name_diversity_not_shown");
		if (nonConcentrated) evidence.Add("joint_growth_not_dominated_by_one_game");
		else blockers.Add("growth_concentrated_or_unknown");
		if (comparable)
		{
			if (outperform) evidence.Add("median_above_both_exclusive_baselines");
			else blockers.Add("no_relative_outperformance_of_both_baselines");
		}
		else
		{
			blockers.Add("exclusive_comparator_coverage_insufficient");
			cautions.Add("do_not_interpret_missing_comparators_as_zero_growth");
		}
		if (metric == "ccu") cautions.Add("ccu_percent_change_is_not_visits_velocity");
		if (pair.Joint.Any(game => game.CreatedAtUtc is null)) cautions.Add("some_creation_dates_unknown");

		return new MechanicThemeCombination(pair.Mechanic, pair.Theme, status, joint, mechanicOnly,
			themeOnly, recent, differentNames, share, mechanicEdge, themeEdge, comparison,
			pair.Joint.Select(game => game.UniverseId).Distinct().Order().Take(MechanicThemeCombinationPolicy.ExampleIdsPerPair).ToArray(),
			evidence, blockers, cautions);
	}

	private static decimal? PositiveShare(IEnumerable<MechanicThemeGame> games)
	{
		try
		{
			decimal sum = 0m;
			decimal maximum = 0m;
			foreach (MechanicThemeGame game in games)
			{
				decimal change = game.Window!.Change!.Difference;
				sum += change;
				maximum = Math.Max(maximum, change);
			}
			return sum > 0 ? 100m * (maximum / sum) : null;
		}
		catch (OverflowException)
		{
			return null;
		}
	}
}
