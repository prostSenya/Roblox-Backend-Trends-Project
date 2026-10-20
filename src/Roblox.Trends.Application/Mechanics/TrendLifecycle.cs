using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Mechanics;

/// <summary>
/// A versioned, descriptive research classifier, not an estimate of future peak or market share.
/// Historical states must only be derived from ACTUALLY persisted daily captures.
/// </summary>
public static class TrendLifecyclePolicy
{
    public const string Version = "roblox-label-lifecycle-v1-draft";
    public const int MaximumHistoryDays = 45;
    public const int MaximumCaptureBytes = 1048576;
    public const int MinimumDecliningGames = 3;
    public const decimal MinimumMedianGrowthAccelerationPoints = 5m;
    public const int MinimumBroadAdoptionEligible = 10;
    public const int MinimumBroadAdoptionTotal = 15;
}

public sealed record TrendLifecyclePoint(
    string Label,
    string Stage,
    string SignalStatus,
    int TotalGames,
    int EligibleGames,
    int RisingGames,
    int FallingGames,
    int RecentGames,
    decimal? MedianPercent,
    int AcceleratingGames,
    decimal? TopPositiveDeltaSharePercent,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);

/// <summary>Immutable daily observation: one capture for one label type/metric/window/UTC date.</summary>
public sealed record TrendLifecycleCapture(
    DateTime DayUtc,
    DateTime SampledAtUtc,
    string LabelType,
    string Metric,
    int Days,
    string LifecyclePolicyVersion,
    string EarlySignalPolicyVersion,
    string GrowthPolicyVersion,
    string MembershipScope,
    int CatalogGames,
    int AcceptedLabeledGames,
    IReadOnlyList<TrendLifecyclePoint> Labels);

public sealed record TrendLifecycleCaptureResult(
    string Status, DateTime DayUtc, int Labels, string? Reason);

public sealed record TrendLifecycleDay(DateTime DayUtc, DateTime SampledAtUtc,
    string Stage, string SignalStatus, string? CapturePolicySignature, TrendLifecyclePoint? Evidence);

public sealed record TrendLifecycleTransition(
    DateTime FromDayUtc, DateTime ToDayUtc, string FromStage, string ToStage,
    string Kind, int UnobservedDays);

public sealed record TrendLifecycleLabelHistory(
    string Label, string CurrentStage, DateTime? FirstObservedAtUtc,
    int ConsecutiveObservedDaysInStage, int? ObservedDaysFromEmergingToAcceleration,
    IReadOnlyList<TrendLifecycleDay> History,
    IReadOnlyList<TrendLifecycleTransition> Transitions,
    IReadOnlyList<string> Cautions);

public sealed record TrendLifecycleReport(
    string Status, string LabelType, string Metric, int Days, int HistoryDays,
    string PolicyVersion, string CaptureMethod, string MembershipScope,
    int CapturedDays, int MissingCaptureDays,
    IReadOnlyList<TrendLifecycleLabelHistory> Labels);

public interface ITrendLifecycleStore
{
    Task<TrendLifecycleCaptureResult> CaptureAsync(string labelType, string metric, int days,
        CancellationToken cancellationToken);
    Task<TrendLifecycleReport> ReadAsync(string labelType, string metric, int days,
        int historyDays, CancellationToken cancellationToken);
}

public static class TrendLifecycleEvaluator
{
    public static TrendLifecycleCapture FromEarlySignalReport(EarlySignalReport report)
    {
        if (report.Status != "complete" || report.CatalogGames is null || report.AcceptedLabeledGames is null)
            throw new ArgumentException("Cannot persist an incomplete early-signal report.", nameof(report));
        DateTime day = DateTime.SpecifyKind(report.AsOfUtc.Date, DateTimeKind.Utc);
        var points = report.Signals.Select(signal =>
        {
            EarlySignalSnapshot current = signal.History[^1];
            EarlySignalSnapshot? previous = signal.History.Count >= 2 ? signal.History[^2] : null;
            string stage = Classify(current, previous);
            return new TrendLifecyclePoint(signal.Label, stage, current.Status, current.TotalGames,
                current.MetricEligibleGames, current.RisingGames, current.FallingGames, current.RecentGames,
                current.MedianPercent, current.AcceleratingGames, current.TopPositiveDeltaSharePercent,
                current.Evidence, current.BlockingReasons, current.Cautions);
        }).OrderBy(row => row.Label, StringComparer.Ordinal).ToArray();
        return new TrendLifecycleCapture(day, report.AsOfUtc, report.LabelType, report.Metric, report.Days,
            TrendLifecyclePolicy.Version, report.PolicyVersion, report.GrowthPolicyVersion,
            report.MembershipScope, report.CatalogGames.Value, report.AcceptedLabeledGames.Value, points);
    }

    public static string Classify(EarlySignalSnapshot current, EarlySignalSnapshot? previous)
    {
        if (current.Status == "insufficient_data") return "insufficient_data";
        if (current.MetricEligibleGames >= 5
            && current.FallingGames >= TrendLifecyclePolicy.MinimumDecliningGames
            && current.FallingGames * 5 >= current.MetricEligibleGames * 3
            && current.MedianPercent is < 0) return "declining_activity";
        if (current.Status == "emerging_candidate")
        {
            if (previous is { Status: "emerging_candidate", MedianPercent: decimal previousMedian }
                && current.MedianPercent is decimal currentMedian
                && currentMedian - previousMedian >= TrendLifecyclePolicy.MinimumMedianGrowthAccelerationPoints
                && current.RisingGames >= previous.RisingGames)
                return "accelerating";
            return "emerging";
        }
        // Broad adoption is breadth among RETAINED accepted labels, not evidence of a market peak.
        if (current.TotalGames >= TrendLifecyclePolicy.MinimumBroadAdoptionTotal
            && current.MetricEligibleGames >= TrendLifecyclePolicy.MinimumBroadAdoptionEligible
            && current.RecentGames < EarlyTrendSignalPolicy.MinimumRecentGames)
            return "broad_adoption";
        return current.Status == "watch" ? "watch" : "quiet";
    }

    public static TrendLifecycleReport Build(string labelType, string metric, int days, int historyDays,
        DateTime nowUtc, IReadOnlyList<TrendLifecycleCapture> captures)
    {
        if (historyDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays)
            throw new ArgumentOutOfRangeException(nameof(historyDays));
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC required.", nameof(nowUtc));
        DateTime today = DateTime.SpecifyKind(nowUtc.Date, DateTimeKind.Utc);
        DateTime firstDay = today.AddDays(1 - historyDays);
        var ordered = captures.Where(capture => capture.DayUtc >= firstDay && capture.DayUtc <= today)
            .OrderBy(capture => capture.DayUtc).ToArray();
        var daysByDate = ordered.GroupBy(capture => capture.DayUtc)
            .ToDictionary(group => group.Key, group => group.Last());
        var labels = ordered.SelectMany(capture => capture.Labels.Select(point => point.Label))
            .Distinct(StringComparer.Ordinal).OrderBy(label => label, StringComparer.Ordinal).ToArray();
        var histories = new List<TrendLifecycleLabelHistory>(labels.Length);
        foreach (string label in labels)
        {
            var history = new List<TrendLifecycleDay>(historyDays);
            var transitions = new List<TrendLifecycleTransition>();
            var cautions = new HashSet<string>(StringComparer.Ordinal);
            for (DateTime date = firstDay; date <= today; date = date.AddDays(1))
            {
                if (!daysByDate.TryGetValue(date, out TrendLifecycleCapture? capture))
                {
                    history.Add(new TrendLifecycleDay(date, default, "not_captured", "not_captured", null, null));
                    continue;
                }
                TrendLifecyclePoint? point = capture.Labels.FirstOrDefault(item => item.Label == label);
                string signature = string.Join("|", capture.LifecyclePolicyVersion,
                    capture.EarlySignalPolicyVersion, capture.GrowthPolicyVersion);
                history.Add(point is null
                    ? new TrendLifecycleDay(date, capture.SampledAtUtc, "not_observed", "not_observed", signature, null)
                    : new TrendLifecycleDay(date, capture.SampledAtUtc, point.Stage, point.SignalStatus, signature, point));
                if (point is null) cautions.Add("label_not_present_in_all_captures");
            }

            TrendLifecycleDay? previousObserved = null;
            foreach (TrendLifecycleDay current in history.Where(day => day.Evidence is not null))
            {
                if (previousObserved is not null && previousObserved.Stage != current.Stage)
                {
                    int skippedDays = (current.DayUtc - previousObserved.DayUtc).Days - 1;
                    bool samePolicy = previousObserved.CapturePolicySignature == current.CapturePolicySignature;
                    transitions.Add(new TrendLifecycleTransition(previousObserved.DayUtc,
                        current.DayUtc, previousObserved.Stage, current.Stage,
                        !samePolicy ? "uncomparable_policy_change"
                            : skippedDays == 0 ? "observed_daily_change" : "observed_change_after_gap",
                        skippedDays));
                    if (skippedDays > 0) cautions.Add("transition_day_unknown_due_to_gap");
                    if (!samePolicy) cautions.Add("classification_policy_changed_between_captures");
                }
                previousObserved = current;
            }
            TrendLifecycleDay latest = history[^1];
            int consecutive = 0;
            if (latest.Evidence is not null)
            {
                for (int i = history.Count - 1; i >= 0; i--)
                {
                    if (history[i].Evidence is null || history[i].Stage != latest.Stage
                        || history[i].CapturePolicySignature != latest.CapturePolicySignature) break;
                    consecutive++;
                }
            }
            int? daysToAcceleration = null;
            int firstEmergingIndex = history.FindIndex(point => point.Stage == "emerging");
            if (firstEmergingIndex >= 0)
            {
                int firstAccelerationIndex = history.FindIndex(firstEmergingIndex + 1,
                    point => point.Stage == "accelerating");
                if (firstAccelerationIndex >= 0 && history.Skip(firstEmergingIndex)
                    .Take(firstAccelerationIndex - firstEmergingIndex + 1)
                    .All(point => point.Evidence is not null
                        && point.CapturePolicySignature == history[firstEmergingIndex].CapturePolicySignature))
                    daysToAcceleration = firstAccelerationIndex - firstEmergingIndex;
            }
            if (history.Any(day => day.Evidence is null)) cautions.Add("capture_or_membership_gaps");
            cautions.Add("history_limited_to_retention_window");
            cautions.Add("label_membership_persisted_at_capture_not_global_historical_truth");
            cautions.Add("stages_are_draft_evidence_not_peak_prediction");
            cautions.Add("membership_changes_can_affect_stage_without_game_metric_change");
            histories.Add(new TrendLifecycleLabelHistory(label, latest.Stage,
                history.FirstOrDefault(day => day.Evidence is not null)?.DayUtc,
                consecutive, daysToAcceleration, history, transitions,
                cautions.Order(StringComparer.Ordinal).ToArray()));
        }
        int captured = daysByDate.Count;
        string status = captured == 0 ? "no_captures" : captured < historyDays ? "partial_history" : "complete";
        return new TrendLifecycleReport(status, labelType, metric, days, historyDays,
            TrendLifecyclePolicy.Version, "immutable_observed_daily_captures_not_backfilled_reconstructions",
            "membership_fixed_per_capture", captured, historyDays - captured, histories);
    }
}
