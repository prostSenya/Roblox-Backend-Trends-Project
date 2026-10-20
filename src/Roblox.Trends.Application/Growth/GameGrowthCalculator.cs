namespace Roblox.Trends.Application.Growth;

/// <summary>Pure, deterministic calculation over an already comparable metric cohort.</summary>
public static class GameGrowthCalculator
{
    public static MetricGrowth Calculate(string metric, IReadOnlyList<GrowthPoint> observations, DateTime asOfUtc)
    {
        if (metric is not ("ccu" or "visits")) throw new ArgumentOutOfRangeException(nameof(metric));
        if (asOfUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("asOfUtc must be UTC", nameof(asOfUtc));
        ArgumentNullException.ThrowIfNull(observations);
        var grouped = observations.Where(point => point.ObservedAtUtc <= asOfUtc && point.Value >= 0)
            .OrderBy(point => point.ObservedAtUtc).GroupBy(point => point.ObservedAtUtc).ToArray();
        // Conflicting values at the same instant cannot be resolved by insertion order.
        var conflicts = grouped.Where(group => group.Select(item => item.Value).Distinct().Skip(1).Any())
            .Select(group => group.Key).ToHashSet();
        var samples = grouped.Where(group => !conflicts.Contains(group.Key))
            .Select(group => group.First()).ToArray();
        bool latestConflicted = grouped.Length > 0 && conflicts.Contains(grouped[^1].Key);
        var newest = latestConflicted ? null : samples.LastOrDefault();
        var fresh = newest is not null && asOfUtc - newest.ObservedAtUtc <= GameGrowthPolicy.MaximumLatestAge;
        var current = fresh ? newest : null;
        GrowthChange? lastChange = null;
        if (samples.Length >= 2 && current is not null)
        {
            var previous = samples[^2];
            if (!HasConflicts(conflicts, previous.ObservedAtUtc, current.ObservedAtUtc)
                && (metric != "visits" || previous.Value <= current.Value))
                lastChange = Change(previous, current);
        }
        var windows = GameGrowthPolicy.PeriodsInDays.Select(days =>
            ComputeWindow(metric, samples, conflicts, current, days, includePreviousRate: true, asOfUtc: asOfUtc)).ToArray();
        string? reason = current is null ? (samples.Length == 0 ? "no_observations" : "latest_stale") : null;
        if (latestConflicted) reason = "conflicting_observations";
        return new MetricGrowth(metric, metric == "ccu" ? "concurrent_players" : "count",
            asOfUtc, newest?.ObservedAtUtc, newest?.Value, reason, lastChange, windows);
    }

    private static GrowthWindow ComputeWindow(string metric, GrowthPoint[] samples, HashSet<DateTime> conflicts,
        GrowthPoint? current, int days, bool includePreviousRate, DateTime asOfUtc)
    {
        // Anchor on the actual latest observation, never on a fabricated sample at asOf.
        DateTime target = (current?.ObservedAtUtc ?? asOfUtc).AddDays(-days);
        int expected = days * (24 / GameGrowthPolicy.SlotHours);
        if (current is null) return Empty(days, target, expected, "insufficient", "latest_missing_or_stale");
        var baseline = Nearest(samples, target);
        DateTime start = current.ObservedAtUtc.AddDays(-days);
        var inside = samples.Where(s => s.ObservedAtUtc > start && s.ObservedAtUtc <= current.ObservedAtUtc).ToArray();
        int covered = inside.Select(sample => SixHourBucket(sample.ObservedAtUtc)).Distinct().Count();
        decimal coverage = Math.Min(1m, (decimal)covered / expected);
        decimal? mean = inside.Length > 0 ? inside.Sum(point => point.Value / inside.Length) : null;
        if (baseline is null || (baseline.ObservedAtUtc - target).Duration() > GameGrowthPolicy.BaselineTolerance
            || baseline.ObservedAtUtc >= current.ObservedAtUtc)
            return new(days, "insufficient", "baseline_outside_tolerance", target, null,
                current.ObservedAtUtc, null, inside.Length, expected, covered, coverage, mean, null, null, null, null, null);

        var interval = samples.Where(point => point.ObservedAtUtc >= baseline.ObservedAtUtc
            && point.ObservedAtUtc <= current.ObservedAtUtc).ToArray();
        string? invalid = HasConflicts(conflicts, baseline.ObservedAtUtc, current.ObservedAtUtc)
            ? "conflicting_observations" : null;
        if (invalid is null && metric == "visits" && interval.Zip(interval.Skip(1), (a, b) => b.Value < a.Value).Any(reset => reset))
            invalid = "counter_reset";
        if (invalid is null && interval.Zip(interval.Skip(1), (a, b) => b.ObservedAtUtc - a.ObservedAtUtc)
            .Any(gap => gap > TimeSpan.FromHours(GameGrowthPolicy.MaximumSampleGapHours)))
            invalid = "interior_gap";
        if (invalid is null && coverage < GameGrowthPolicy.MinimumSlotCoverage) invalid = "insufficient_slot_coverage";
        if (invalid is not null)
            return new(days, "partial", invalid, target, baseline.ObservedAtUtc,
                current.ObservedAtUtc, (current.ObservedAtUtc - baseline.ObservedAtUtc).TotalHours,
                inside.Length, expected, covered, coverage, mean, null, null, null, null, null);

        GrowthChange change = Change(baseline, current);
        decimal? perDay = metric == "visits" ? SafeRate(change.Difference, change.ActualHours) : null;
        decimal? previousRate = null;
        decimal? rateChange = null;
        string? rateReason = null;
        if (metric == "visits" && includePreviousRate)
        {
            if (perDay is null) rateReason = "rate_out_of_range";
            else
            {
                // An equally long preceding window is needed to claim acceleration.
                GrowthWindow previous = ComputeWindow(metric, samples, conflicts, baseline, days, includePreviousRate: false, asOfUtc: baseline.ObservedAtUtc);
                if (previous.Status != "complete" || previous.VisitsPerDay is null)
                    rateReason = "previous_window_insufficient";
                else
                {
                    previousRate = previous.VisitsPerDay;
                    if (previousRate == 0) rateReason = "previous_rate_zero";
                    else
                    {
                        rateChange = SafePercent(perDay.Value - previousRate.Value, previousRate.Value);
                        if (rateChange is null) rateReason = "percent_overflow";
                    }
                }
            }
        }
        return new(days, "complete", null, target, baseline.ObservedAtUtc, current.ObservedAtUtc,
            change.ActualHours, inside.Length, expected, covered, coverage, mean, change,
            perDay, previousRate, rateChange, rateReason);
    }

    private static GrowthWindow Empty(int days, DateTime target, int expected, string status, string reason) =>
        new(days, status, reason, target, null, null, null, 0, expected, 0, 0, null,
            null, null, null, null, null);

    private static GrowthPoint? Nearest(GrowthPoint[] sorted, DateTime target) =>
        sorted.OrderBy(point => (point.ObservedAtUtc - target).Duration())
            .ThenBy(point => point.ObservedAtUtc).FirstOrDefault();

    private static bool HasConflicts(HashSet<DateTime> conflicts, DateTime start, DateTime end) =>
        conflicts.Any(instant => instant >= start && instant <= end);

    private static long SixHourBucket(DateTime utc) => utc.Ticks / TimeSpan.FromHours(6).Ticks;

    private static GrowthChange Change(GrowthPoint baseline, GrowthPoint current)
    {
        decimal difference = current.Value - baseline.Value;
        decimal? percent = baseline.Value == 0 ? null : SafePercent(difference, baseline.Value);
        return new(baseline.ObservedAtUtc, current.ObservedAtUtc,
            (current.ObservedAtUtc - baseline.ObservedAtUtc).TotalHours,
            baseline.Value, current.Value, difference, percent,
            baseline.Value == 0 ? "zero_baseline" : (percent is null ? "percent_overflow" : null));
    }

    private static decimal? SafeRate(decimal difference, double actualHours)
    {
        if (actualHours <= 0) return null;
        try { return difference / (decimal)(actualHours / 24.0); }
        catch (OverflowException) { return null; }
    }

    private static decimal? SafePercent(decimal difference, decimal baseValue)
    {
        try { return difference / baseValue * 100m; }
        catch (OverflowException) { return null; }
    }
}
