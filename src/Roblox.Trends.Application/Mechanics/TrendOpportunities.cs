namespace Roblox.Trends.Application.Mechanics;

/// <summary>
/// Explainable Roblox-only research triage. This is NOT the cross-source Opportunity Score
/// from the design document, a forecast, or a recommendation to deploy a game.
/// </summary>
public static class TrendOpportunityPolicy
{
    public const string Version = "roblox-opportunity-triage-v1-draft";
    public const int MaximumResults = 100;
    public const int DefaultResults = 50;
    public const int DefaultHistoryDays = 30;
    public const int MaximumFreshCaptureAgeDays = 1;
}

public sealed record TrendOpportunityItem(
    string Label,
    string Priority,
    string SuggestedAction,
    string CurrentSignalStatus,
    string? LastCapturedStage,
    DateTime? LastCapturedDayUtc,
    bool HasComparableConsecutiveCaptures,
    bool NewlyEmergingInReconstructedHistory,
    int TotalGames,
    int EligibleGames,
    int RisingGames,
    int RecentGames,
    int AcceleratingGames,
    int DistinctRisingDeveloperDisplayNames,
    decimal? MedianGrowthPercent,
    decimal? TopPositiveDeltaSharePercent,
    decimal? OpportunityScore,
    string Confidence,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);

public sealed record TrendOpportunityReport(
    string Status,
    string LabelType,
    string Metric,
    int Days,
    int HistoryDays,
    DateTime GeneratedAtUtc,
    string PolicyVersion,
    string EarlySignalPolicyVersion,
    string LifecyclePolicyVersion,
    string ScoreStatus,
    string MembershipScope,
    int TotalCurrentLabels,
    int PastLabelsNotCurrentlyAccepted,
    int ReturnedItems,
    bool Truncated,
    int ResearchNowCount,
    int WatchCount,
    int DeferredCount,
    int InsufficientEvidenceCount,
    IReadOnlyList<TrendOpportunityItem> Opportunities,
    IReadOnlyList<string> Cautions);

public interface ITrendOpportunityReader
{
    Task<TrendOpportunityReport> ReadAsync(string labelType, string metric, int days,
        int historyDays, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Pure projection of current accepted labels and actually persisted daily lifecycle captures.
/// Priorities are ordinal heuristics only; no missing cross-source score components are imputed.
/// </summary>
public static class TrendOpportunityEvaluator
{
    public static TrendOpportunityReport Build(EarlySignalReport early, TrendLifecycleReport lifecycle,
        DateTime nowUtc, int limit)
    {
        ArgumentNullException.ThrowIfNull(early);
        ArgumentNullException.ThrowIfNull(lifecycle);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC required.", nameof(nowUtc));
        if (limit is < 1 or > TrendOpportunityPolicy.MaximumResults)
            throw new ArgumentOutOfRangeException(nameof(limit));
        if (early.LabelType != lifecycle.LabelType || early.Metric != lifecycle.Metric
            || early.Days != lifecycle.Days)
            throw new ArgumentException("Early signal and lifecycle scopes do not match.");

        string status = early.Status == "capacity_exceeded" ? "capacity_exceeded"
            : early.Status != "complete" ? "source_unavailable"
            : early.Signals.Count == 0 ? "no_current_labels"
            : lifecycle.Status == "no_captures" ? "lifecycle_not_started"
            : lifecycle.Status == "partial_history" ? "partial_history" : "complete";

        var currentLabels = early.Signals.Select(signal => signal.Label).ToHashSet(StringComparer.Ordinal);
        int pastOnly = lifecycle.Labels.Count(label => !currentLabels.Contains(label.Label));
        var lifeByLabel = lifecycle.Labels.ToDictionary(label => label.Label, StringComparer.Ordinal);
        var opportunities = new List<TrendOpportunityItem>(early.Signals.Count);
        if (early.Status == "complete")
        {
            foreach (EarlySignalLabel signal in early.Signals)
            {
                lifeByLabel.TryGetValue(signal.Label, out TrendLifecycleLabelHistory? history);
                opportunities.Add(Evaluate(signal, history, nowUtc,
                    string.Join("|", lifecycle.PolicyVersion, early.PolicyVersion, early.GrowthPolicyVersion)));
            }
        }
        TrendOpportunityItem[] ordered = opportunities
            .OrderBy(item => PriorityRank(item.Priority))
            .ThenByDescending(item => item.RisingGames)
            .ThenByDescending(item => item.RecentGames)
            .ThenBy(item => item.Label, StringComparer.Ordinal).ToArray();

        string[] cautions =
        [
            "roblox_only_no_external_interest_signal",
            "competition_score_not_available",
            "creator_independence_uses_display_names_not_verified_owner_ids",
            "only_current_retained_accepted_labels_are_prioritized",
            "early_history_is_reconstructed_with_current_membership",
            "lifecycle_history_is_observed_only_where_captured",
            "no_prediction_of_future_peak_or_prototype_success",
            "triage_thresholds_uncalibrated",
            "live_signals_and_saved_captures_have_distinct_sampling_times"
        ];
        return new TrendOpportunityReport(status, early.LabelType, early.Metric, early.Days,
            lifecycle.HistoryDays, nowUtc, TrendOpportunityPolicy.Version, early.PolicyVersion,
            lifecycle.PolicyVersion,
            "unavailable_missing_external_interest_competition_and_calibrated_confidence",
            early.MembershipScope,
            early.Status == "complete" ? currentLabels.Count : 0, pastOnly,
            Math.Min(ordered.Length, limit), ordered.Length > limit,
            ordered.Count(item => item.Priority == "research_now"),
            ordered.Count(item => item.Priority == "watch"),
            ordered.Count(item => item.Priority == "defer"),
            ordered.Count(item => item.Priority == "insufficient_evidence"),
            ordered.Take(limit).ToArray(), cautions);
    }

    private static TrendOpportunityItem Evaluate(EarlySignalLabel signal,
        TrendLifecycleLabelHistory? history, DateTime nowUtc, string expectedPolicySignature)
    {
        EarlySignalSnapshot current = signal.History[^1];
        var observed = history?.History.Where(day => day.Evidence is not null)
            .OrderBy(day => day.DayUtc).ToArray() ?? [];
        TrendLifecycleDay? last = observed.Length > 0 ? observed[^1] : null;
        TrendLifecycleDay? previous = observed.Length > 1 ? observed[^2] : null;
        DateTime today = DateTime.SpecifyKind(nowUtc.Date, DateTimeKind.Utc);
        int ageDays = last is null ? int.MaxValue : (today - last.DayUtc).Days;
        bool fresh = ageDays >= 0 && ageDays <= TrendOpportunityPolicy.MaximumFreshCaptureAgeDays;
        bool comparablePair = fresh && last is not null && previous is not null
            && (last.DayUtc - previous.DayUtc).Days == 1
            && last.CapturePolicySignature == previous.CapturePolicySignature;
        bool sameCurrentPolicy = last?.CapturePolicySignature == expectedPolicySignature;
        bool confirmedTwoDays = comparablePair && sameCurrentPolicy
            && last!.Stage is ("emerging" or "accelerating")
            && previous!.Stage is ("emerging" or "accelerating");
        bool lateOrDeclining = fresh && last?.Stage is ("broad_adoption" or "declining_activity");
        bool currentlyEmerging = current.Status == "emerging_candidate";

        string priority;
        string action;
        if (current.Status == "insufficient_data")
        {
            priority = "insufficient_evidence";
            action = "collect_comparable_history";
        }
        else if (currentlyEmerging && confirmedTwoDays)
        {
            priority = "research_now";
            action = "review_games_and_consider_small_prototype";
        }
        else if (currentlyEmerging || current.Status == "watch"
            || (fresh && last?.Stage is ("emerging" or "accelerating")))
        {
            priority = "watch";
            action = "review_games_and_capture_next_day";
        }
        else
        {
            priority = "defer";
            action = lateOrDeclining ? "review_maturity_or_decline" : "no_current_positive_signal";
        }

        var evidence = new List<string>(current.Evidence);
        var blockers = new List<string>(current.BlockingReasons);
        var cautions = new HashSet<string>(current.Cautions, StringComparer.Ordinal)
        {
            "research_priority_not_numeric_opportunity_score",
            "roblox_only_no_independent_cross_platform_confirmation"
        };
        if (last is null)
        {
            blockers.Add("daily_lifecycle_capture_unavailable");
            cautions.Add("historical_stage_has_not_been_observed");
        }
        else
        {
            if (fresh) evidence.Add("recent_persisted_lifecycle_capture");
            else
            {
                blockers.Add("lifecycle_capture_stale");
                cautions.Add("last_lifecycle_stage_may_be_outdated");
            }
            if (comparablePair) evidence.Add("two_comparable_consecutive_daily_captures");
            else blockers.Add("no_comparable_consecutive_daily_captures");
            if (!sameCurrentPolicy)
            {
                blockers.Add("capture_policy_differs_from_current_policy");
                cautions.Add("cannot_confirm_current_signal_with_old_policy");
            }
            if (lateOrDeclining) cautions.Add("retained_catalog_stage_suggests_maturity_or_decline");
        }
        if (currentlyEmerging && !confirmedTwoDays)
            blockers.Add("emerging_signal_not_confirmed_across_two_captured_days");
        if (current.GamesWithKnownCreationDate < current.TotalGames)
            cautions.Add("some_games_have_no_creation_date");
        if (current.DistinctRisingDeveloperNames > 0)
            cautions.Add("developer_count_based_on_display_names");
        if (signal.NewlyEmergingComparedWithPreviousDay)
            cautions.Add("newly_emerging_is_reconstructed_not_historical_capture");

        // A label is never promoted solely because a previous capture showed growth.
        // An absent current label is excluded from this report entirely.
        return new TrendOpportunityItem(signal.Label, priority, action, current.Status,
            last?.Stage, last?.DayUtc, comparablePair, signal.NewlyEmergingComparedWithPreviousDay,
            current.TotalGames, current.MetricEligibleGames, current.RisingGames, current.RecentGames,
            current.AcceleratingGames, current.DistinctRisingDeveloperNames, current.MedianPercent,
            current.TopPositiveDeltaSharePercent, null,
            current.Status == "insufficient_data" ? "unavailable" : "low_roblox_only",
            evidence.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            blockers.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            cautions.Order(StringComparer.Ordinal).ToArray());
    }

    private static int PriorityRank(string priority)
    {
        if (priority == "research_now") return 0;
        if (priority == "watch") return 1;
        if (priority == "defer") return 2;
        if (priority == "insufficient_evidence") return 3;
        return 4;
    }
}
