namespace Roblox.Trends.Application.Growth;

/// <summary>
/// Conservative experimental qualification for 6-hour observations. Thresholds are product
/// hypotheses, not statistically validated cut-offs or a measure of unique daily players.
/// </summary>
public static class GameQualificationPolicy
{
    public const string Version = "roblox-qualification-v1-experimental";
    public const decimal CcuGrowthPercent = 50m;
    public const decimal MinimumCcuMeanIncrease = 10m;
    public const decimal MinimumCurrentCcuMean = 10m;
    public const int MinimumConfirmingCcuSamples = 3;
    public const decimal VisitsRateGrowthPercent = 35m;
    public const decimal MinimumVisitsRateIncreasePerDay = 30m;
    public const decimal MinimumVisitsRatePerDay = 50m;
    public const int MinimumConfirmingVisitsIntervals = 2;
    public const decimal ReserveMaximumCcuMean = 20m;
    public const decimal ReserveMaximumVisitsPerDay = 100m;
}

public sealed record GrowthQualification(
    string Status, string Reason, string PolicyVersion,
    string CcuSignal, string VisitsSignal,
    decimal? CurrentCcuMean, decimal? PreviousCcuMean,
    decimal? CurrentVisitsPerDay, decimal? PreviousVisitsPerDay);

/// <summary>
/// A positive signal from either independent metric is enough. No failure, missing sample,
/// counter reset or single CCU spike is interpreted as evidence of stagnation.
/// </summary>
public static class GameQualificationEvaluator
{
    public static GrowthQualification Evaluate(IReadOnlyList<GrowthPoint> ccuPoints,
        IReadOnlyList<GrowthPoint> visitsPoints, DateTime asOfUtc)
    {
        ArgumentNullException.ThrowIfNull(ccuPoints);
        ArgumentNullException.ThrowIfNull(visitsPoints);
        MetricGrowth ccu = GameGrowthCalculator.Calculate("ccu", ccuPoints, asOfUtc);
        MetricGrowth visits = GameGrowthCalculator.Calculate("visits", visitsPoints, asOfUtc);
        GrowthWindow currentCcu = ccu.Windows.Single(window => window.Days == 1);
        GrowthWindow currentVisits = visits.Windows.Single(window => window.Days == 1);
        GrowthWindow olderCcu = currentCcu.Status == "complete" && ccu.LatestAtUtc is { } latest
            ? GameGrowthCalculator.Calculate("ccu", ccuPoints, latest.AddDays(-1)).Windows.Single(window => window.Days == 1)
            : currentCcu;

        decimal? currentMean = currentCcu.Status == "complete" ? currentCcu.SampledMean : null;
        decimal? previousMean = olderCcu.Status == "complete" ? olderCcu.SampledMean : null;
        string ccuSignal = "insufficient_history";
        if (currentMean.HasValue && previousMean.HasValue && ccu.LatestAtUtc is { } newest)
        {
            decimal requiredMean = previousMean.Value * (1m + GameQualificationPolicy.CcuGrowthPercent / 100m);
            int confirmingSamples = ccuPoints.Where(point => point.ObservedAtUtc > newest.AddDays(-1)
                    && point.ObservedAtUtc <= newest && point.Value >= 0)
                .GroupBy(point => point.ObservedAtUtc)
                .Where(group => group.Select(point => point.Value).Distinct().Count() == 1)
                .Count(group => group.First().Value >= previousMean.Value + GameQualificationPolicy.MinimumCcuMeanIncrease);
            ccuSignal = currentMean.Value >= GameQualificationPolicy.MinimumCurrentCcuMean
                && currentMean.Value - previousMean.Value >= GameQualificationPolicy.MinimumCcuMeanIncrease
                && (previousMean.Value == 0 || currentMean.Value >= requiredMean)
                && confirmingSamples >= GameQualificationPolicy.MinimumConfirmingCcuSamples
                ? "confirmed_rise" : "not_confirmed";
        }

        string visitsSignal = "insufficient_history";
        if (currentVisits.Status == "complete")
        {
            decimal? currentRate = currentVisits.VisitsPerDay;
            decimal? previousRate = currentVisits.PreviousVisitsPerDay;
            if (currentRate.HasValue && previousRate.HasValue)
            {
                // A single 6h ingestion spike is insufficient even if the 24h total jumps.
                DateTime visitsStart = currentVisits.ActualStartUtc ?? DateTime.MinValue;
                DateTime visitsEnd = visits.LatestAtUtc ?? DateTime.MinValue;
                var visitSamples = visitsPoints.Where(point => point.ObservedAtUtc >= visitsStart
                        && point.ObservedAtUtc <= visitsEnd)
                    .OrderBy(point => point.ObservedAtUtc).ToArray();
                int positiveIntervals = visitSamples.Zip(visitSamples.Skip(1),
                        (older, newer) => newer.Value - older.Value)
                    .Count(increase => increase >= GameQualificationPolicy.MinimumVisitsRateIncreasePerDay / 4m);
                visitsSignal = positiveIntervals >= GameQualificationPolicy.MinimumConfirmingVisitsIntervals
                    && currentRate.Value >= GameQualificationPolicy.MinimumVisitsRatePerDay
                    && currentRate.Value - previousRate.Value >= GameQualificationPolicy.MinimumVisitsRateIncreasePerDay
                    && (previousRate.Value == 0 || currentRate.Value >= previousRate.Value * (1m + GameQualificationPolicy.VisitsRateGrowthPercent / 100m))
                    ? "confirmed_rise" : "not_confirmed";
            }
        }

        bool rising = ccuSignal == "confirmed_rise" || visitsSignal == "confirmed_rise";
        bool completeSevenDayCcu = ccu.Windows.Single(window => window.Days == 7).Status == "complete";
        bool completeSevenDayVisits = visits.Windows.Single(window => window.Days == 7).Status == "complete";
        bool completeThreeDayCcu = ccu.Windows.Single(window => window.Days == 3).Status == "complete";
        bool completeThreeDayVisits = visits.Windows.Single(window => window.Days == 3).Status == "complete";
        bool adequateHistory = ccuSignal != "insufficient_history" && visitsSignal != "insufficient_history"
            && completeSevenDayCcu && completeSevenDayVisits && completeThreeDayCcu && completeThreeDayVisits;
        bool low = adequateHistory
            && ccu.Windows.Single(window => window.Days == 7).SampledMean <= GameQualificationPolicy.ReserveMaximumCcuMean
            && ccu.Windows.Single(window => window.Days == 3).SampledMean <= GameQualificationPolicy.ReserveMaximumCcuMean
            && currentMean <= GameQualificationPolicy.ReserveMaximumCcuMean
            && visits.Windows.Single(window => window.Days == 7).VisitsPerDay <= GameQualificationPolicy.ReserveMaximumVisitsPerDay
            && visits.Windows.Single(window => window.Days == 3).VisitsPerDay <= GameQualificationPolicy.ReserveMaximumVisitsPerDay
            && currentVisits.VisitsPerDay <= GameQualificationPolicy.ReserveMaximumVisitsPerDay;

        string status = rising ? "rising" : !adequateHistory ? "undetermined" : low ? "stable_low" : "observed_not_rising";
        string reason = rising ? (ccuSignal == "confirmed_rise" ? "confirmed_ccu_growth" : "confirmed_visits_rate_growth")
            : !adequateHistory ? "insufficient_comparable_history" : low ? "seven_day_low_activity_without_rise" : "growth_not_confirmed";
        return new(status, reason, GameQualificationPolicy.Version, ccuSignal, visitsSignal,
            currentMean, previousMean, currentVisits.VisitsPerDay, currentVisits.PreviousVisitsPerDay);
    }
}
