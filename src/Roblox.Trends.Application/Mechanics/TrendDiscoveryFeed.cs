namespace Roblox.Trends.Application.Mechanics;

/// <summary>
/// Read-only, Roblox-only research feed. A feed item is a lead backed by existing evidence,
/// not an Opportunity Score, prediction, recommendation to invest, or daily notification.
/// </summary>
public static class TrendDiscoveryFeedPolicy
{
	public const string Version = "roblox-trend-discovery-feed-v1-draft";
	public const int DefaultResults = 50;
	public const int MaximumResults = 100;
	public const int DefaultHistoryDays = 30;
	public const int SourceResultLimit = 100;
}

public sealed record TrendFeedTransition(
	DateTime FromDayUtc, DateTime ToDayUtc, string FromStage, string ToStage);

public sealed record TrendDiscoveryFeedItem(
	string Id,
	string Kind,
	string Priority,
	string SourceStatus,
	string? LabelType,
	string? Label,
	string? Mechanic,
	string? Theme,
	string SuggestedAction,
	int Games,
	int EligibleGames,
	int RisingGames,
	int RecentGames,
	decimal? MedianGrowthPercent,
	string? LastCapturedStage,
	TrendFeedTransition? RecentObservedTransition,
	IReadOnlyList<long> ExampleUniverseIds,
	IReadOnlyList<string> Evidence,
	IReadOnlyList<string> BlockingReasons,
	IReadOnlyList<string> Cautions);

public sealed record TrendDiscoveryFeedReport(
	string Status,
	string Metric,
	int Days,
	int HistoryDays,
	DateTime GeneratedAtUtc,
	string PolicyVersion,
	string OpportunityPolicyVersion,
	string CombinationPolicyVersion,
	string LifecyclePolicyVersion,
	string MembershipScope,
	int TotalEligibleFindings,
	int ReturnedItems,
	bool Truncated,
	int ResearchNowLabels,
	int CandidatePairs,
	int WatchItems,
	int RecentObservedTransitions,
	IReadOnlyList<TrendDiscoveryFeedItem> Items,
	IReadOnlyList<string> Cautions);

public interface ITrendDiscoveryFeedReader
{
	Task<TrendDiscoveryFeedReport> ReadAsync(string metric, int days, int historyDays,
		int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Deterministic union of two current accepted-label opportunity reports, two observed
/// lifecycle histories and one co-occurrence report. No new formula or independent scoring.
/// </summary>
public static class TrendDiscoveryFeedEvaluator
{
	public static TrendDiscoveryFeedReport Build(
		TrendOpportunityReport mechanics,
		TrendOpportunityReport themes,
		TrendLifecycleReport mechanicLifecycle,
		TrendLifecycleReport themeLifecycle,
		MechanicThemeCombinationReport combinations,
		DateTime nowUtc,
		int limit)
	{
		ArgumentNullException.ThrowIfNull(mechanics);
		ArgumentNullException.ThrowIfNull(themes);
		ArgumentNullException.ThrowIfNull(mechanicLifecycle);
		ArgumentNullException.ThrowIfNull(themeLifecycle);
		ArgumentNullException.ThrowIfNull(combinations);
		if (nowUtc.Kind != DateTimeKind.Utc || limit is < 1 or > TrendDiscoveryFeedPolicy.MaximumResults)
		{
			throw new ArgumentException("Expected UTC and a valid feed limit.");
		}

		string metric = mechanics.Metric;
		int days = mechanics.Days;
		int historyDays = mechanics.HistoryDays;
		if (mechanics.LabelType != "mechanic" || themes.LabelType != "theme"
			|| mechanicLifecycle.LabelType != "mechanic" || themeLifecycle.LabelType != "theme"
			|| themes.Metric != metric || mechanicLifecycle.Metric != metric || themeLifecycle.Metric != metric
			|| combinations.Metric != metric || themes.Days != days || mechanicLifecycle.Days != days
			|| themeLifecycle.Days != days || combinations.Days != days
			|| themes.HistoryDays != historyDays || mechanicLifecycle.HistoryDays != historyDays
			|| themeLifecycle.HistoryDays != historyDays)
		{
			throw new ArgumentException("Feed sources must describe the same metric, period and history window.");
		}

		// A capped source is NOT a trustworthy global ranking. Fail closed without a misleading subset.
		bool sourceCapacityExceeded = mechanics.Status == "capacity_exceeded"
			|| themes.Status == "capacity_exceeded" || combinations.Status == "capacity_exceeded";
		bool sourceUnavailable = mechanics.Status == "source_unavailable" || themes.Status == "source_unavailable";
		string[] baseCautions =
		[
			"roblox_only_without_external_interest_or_competition",
			"not_a_prediction_or_numeric_opportunity_score",
			"current_accepted_label_membership_not_historical_truth",
			"label_and_pair_thresholds_are_uncalibrated",
			"display_names_do_not_prove_independent_developers",
			"pair_cooccurrence_is_not_causation",
			"feed_is_generated_on_request_not_a_saved_daily_alert"
		];
		if (sourceCapacityExceeded || sourceUnavailable)
		{
			return new TrendDiscoveryFeedReport(sourceCapacityExceeded ? "capacity_exceeded" : "source_unavailable",
				metric, days, historyDays, nowUtc, TrendDiscoveryFeedPolicy.Version,
				TrendOpportunityPolicy.Version, MechanicThemeCombinationPolicy.Version,
				TrendLifecyclePolicy.Version, "current_retained_accepted_evidence",
				0, 0, false, 0, 0, 0, 0, [],
				[..baseCautions, "no_partial_feed_returned_when_source_is_unavailable_or_capacity_exceeded"]);
		}

		var items = new List<TrendDiscoveryFeedItem>();
		AddLabelItems(items, mechanics, mechanicLifecycle, nowUtc);
		AddLabelItems(items, themes, themeLifecycle, nowUtc);
		foreach (MechanicThemeCombination pair in combinations.Combinations)
		{
			if (pair.Status is not ("research_candidate" or "watch"))
			{
				continue;
			}

			items.Add(new TrendDiscoveryFeedItem(
				$"pair:{pair.Mechanic.Length}:{pair.Mechanic}:{pair.Theme.Length}:{pair.Theme}",
				"mechanic_theme_pair", pair.Status == "research_candidate" ? "research_candidate" : "watch",
				pair.Status, null, null, pair.Mechanic, pair.Theme,
				pair.Status == "research_candidate" ? "inspect_pair_and_exclusive_baselines" : "watch_pair_and_collect_more_windows",
				pair.Joint.TotalGames, pair.Joint.MetricEligibleGames, pair.Joint.RisingGames,
				pair.RecentGames, pair.Joint.PercentMedian, null, null, pair.ExampleUniverseIds,
				pair.Evidence, pair.BlockingReasons,
				[..pair.Cautions, "example_ids_are_not_ranked_growth_drivers",
				 "pair_has_no_two_day_lifecycle_confirmation"]));
		}

		TrendDiscoveryFeedItem[] ranked = items
			.OrderBy(item => Rank(item.Priority))
			.ThenByDescending(item => item.RecentObservedTransition is not null)
			.ThenByDescending(item => item.RisingGames)
			.ThenByDescending(item => item.RecentGames)
			.ThenBy(item => item.Id, StringComparer.Ordinal)
			.ToArray();

		bool limitedSource = mechanics.Truncated || themes.Truncated || combinations.Truncated;
		bool noCaptureHistory = mechanicLifecycle.Status == "no_captures"
			|| themeLifecycle.Status == "no_captures";
		bool gaps = mechanicLifecycle.Status == "partial_history"
			|| themeLifecycle.Status == "partial_history";
		string status = limitedSource ? "partial_source_limit"
			: ranked.Length == 0 ? "no_findings"
			: noCaptureHistory ? "provisional_missing_lifecycle_captures"
			: gaps ? "partial_lifecycle_history" : "complete";
		var cautions = new List<string>(baseCautions);
		if (limitedSource) cautions.Add("source_results_limited_to_first_100_items_not_global_full_feed");
		if (noCaptureHistory) cautions.Add("one_or_both_label_types_have_no_saved_lifecycle_captures");
		if (gaps) cautions.Add("lifecycle_days_missing_or_incomplete");
		if (combinations.AsOfUtc != nowUtc) cautions.Add("source_sample_times_differ");

		return new TrendDiscoveryFeedReport(status, metric, days, historyDays, nowUtc,
			TrendDiscoveryFeedPolicy.Version, TrendOpportunityPolicy.Version,
			MechanicThemeCombinationPolicy.Version, TrendLifecyclePolicy.Version,
			"current_retained_accepted_evidence_not_reconstructed_historical_membership",
			ranked.Length, Math.Min(ranked.Length, limit), ranked.Length > limit || limitedSource,
			ranked.Count(item => item.Kind == "label" && item.Priority == "research_now"),
			ranked.Count(item => item.Kind == "mechanic_theme_pair" && item.Priority == "research_candidate"),
			ranked.Count(item => item.Priority == "watch"),
			ranked.Count(item => item.RecentObservedTransition is not null),
			ranked.Take(limit).ToArray(), cautions);
	}

	private static void AddLabelItems(List<TrendDiscoveryFeedItem> items, TrendOpportunityReport opportunities,
		TrendLifecycleReport lifecycle, DateTime nowUtc)
	{
		var histories = lifecycle.Labels.ToDictionary(history => history.Label, StringComparer.Ordinal);
		DateTime today = DateTime.SpecifyKind(nowUtc.Date, DateTimeKind.Utc);
		foreach (TrendOpportunityItem opportunity in opportunities.Opportunities)
		{
			// Only current accepted/current-evidence labels. Past-only lifecycle labels are never reintroduced.
			bool isActiveLead = opportunity.Priority is "research_now" or "watch";
			TrendFeedTransition? recentTransition = null;
			if (histories.TryGetValue(opportunity.Label, out TrendLifecycleLabelHistory? history))
			{
				TrendLifecycleTransition? transition = history.Transitions
					.LastOrDefault(value => value.Kind == "observed_daily_change"
						&& value.ToDayUtc >= today.AddDays(-1) && value.ToDayUtc <= today
						&& value.ToStage == history.CurrentStage);
				if (transition is not null)
				{
					recentTransition = new TrendFeedTransition(transition.FromDayUtc,
						transition.ToDayUtc, transition.FromStage, transition.ToStage);
				}
			}

			if (!isActiveLead && recentTransition is null)
			{
				continue;
			}

			items.Add(new TrendDiscoveryFeedItem(
				$"label:{opportunities.LabelType}:{opportunity.Label.Length}:{opportunity.Label}",
				isActiveLead ? "label" : "stage_change",
				isActiveLead ? opportunity.Priority : "context",
				opportunity.CurrentSignalStatus,
				opportunities.LabelType, opportunity.Label, null, null,
				isActiveLead ? opportunity.SuggestedAction : "review_observed_lifecycle_transition",
				opportunity.TotalGames, opportunity.EligibleGames, opportunity.RisingGames,
				opportunity.RecentGames, opportunity.MedianGrowthPercent, opportunity.LastCapturedStage,
				recentTransition, [], opportunity.Evidence, opportunity.BlockingReasons,
				[..opportunity.Cautions, "no_individual_game_examples_in_label_opportunity_source",
				 "stage_transition_is_not_a_prediction_of_growth"]));
		}
	}

	private static int Rank(string priority)
	{
		if (priority == "research_now") return 0;
		if (priority == "research_candidate") return 1;
		if (priority == "watch") return 2;
		return 3;
	}
}
