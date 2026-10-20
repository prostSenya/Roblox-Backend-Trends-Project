using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

/// <summary>Experimental reserve policy. Does not override 14-day Charts follow-up.</summary>
public static class CandidateObservationPolicy
{
    public const string Version = "candidate-observation-v1-experimental";
    public static readonly TimeSpan ActiveInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan ReserveInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan ProbeDuration = TimeSpan.FromHours(72);
    public const int MaximumJobsPerSchedulerTick = 8;
    public const int MaximumCandidatesPerSchedulerTick = 32;

    public static CandidateObservationDecision Decide(string? previousMode, DateTime? modeSinceUtc,
        GrowthQualification qualification, IReadOnlyList<GrowthPoint> ccuPoints,
        IReadOnlyList<GrowthPoint> visitsPoints, bool chartsOwned, DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("UTC required.", nameof(nowUtc));
        if (chartsOwned) return new("charts", "charts_follow_up_has_priority", ActiveInterval);
        if (qualification.Status == "rising")
            return new("active", qualification.Reason, ActiveInterval);
        if (previousMode == "probe")
        {
            if (modeSinceUtc.HasValue && nowUtc - modeSinceUtc.Value >= ProbeDuration
                && GameGrowthCalculator.Calculate("ccu", ccuPoints, nowUtc).Windows[0].Status == "complete"
                && GameGrowthCalculator.Calculate("visits", visitsPoints, nowUtc).Windows[0].Status == "complete")
                return new("reserve", "probe_finished_without_confirmed_growth", ReserveInterval);
            return new("probe", "collecting_dense_confirmation_samples", ProbeInterval);
        }
        if (previousMode == "reserve")
        {
            if (ProbeTriggered(ccuPoints, visitsPoints, nowUtc))
                return new("probe", "coarse_growth_requires_confirmation", ProbeInterval);
            return new("reserve", "awaiting_confirmed_growth", ReserveInterval);
        }
        if (qualification.Status == "stable_low")
            return new("reserve", qualification.Reason, ReserveInterval);
        return new("active", qualification.Status == "undetermined"
            ? "insufficient_history_kept_active" : "activity_above_reserve_threshold", ActiveInterval);
    }

    private static bool ProbeTriggered(IReadOnlyList<GrowthPoint> ccuPoints,
        IReadOnlyList<GrowthPoint> visitsPoints, DateTime nowUtc)
    {
        // Coarse daily reserve values may only trigger dense monitoring, NEVER qualification.
        var ccu = ccuPoints.Where(point => point.Value >= 0 && point.ObservedAtUtc <= nowUtc)
            .OrderByDescending(point => point.ObservedAtUtc).Take(2).ToArray();
        if (ccu.Length == 2 && ccu[0].ObservedAtUtc - ccu[1].ObservedAtUtc >= TimeSpan.FromHours(18)
            && ccu[0].ObservedAtUtc - ccu[1].ObservedAtUtc <= TimeSpan.FromHours(30)
            && ccu[0].Value >= ccu[1].Value * 1.5m && ccu[0].Value - ccu[1].Value >= 10m)
            return true;
        var visits = visitsPoints.Where(point => point.Value >= 0 && point.ObservedAtUtc <= nowUtc)
            .OrderByDescending(point => point.ObservedAtUtc).Take(3).ToArray();
        if (visits.Length != 3) return false;
        var recentHours = (visits[0].ObservedAtUtc - visits[1].ObservedAtUtc).TotalHours;
        var previousHours = (visits[1].ObservedAtUtc - visits[2].ObservedAtUtc).TotalHours;
        if (recentHours is < 18 or > 30 || previousHours is < 18 or > 30
            || visits[0].Value < visits[1].Value || visits[1].Value < visits[2].Value) return false;
        decimal currentRate = (visits[0].Value - visits[1].Value) * 24m / (decimal)recentHours;
        decimal previousRate = (visits[1].Value - visits[2].Value) * 24m / (decimal)previousHours;
        return currentRate >= GameQualificationPolicy.MinimumVisitsRatePerDay
            && currentRate - previousRate >= GameQualificationPolicy.MinimumVisitsRateIncreasePerDay
            && (previousRate == 0 || currentRate >= previousRate * 1.35m);
    }
}

public sealed record CandidateObservationDecision(string Mode, string Reason, TimeSpan Interval);

public sealed record CandidateMonitoringOutcome(int DueCandidates, int Scheduled, int Deferred,
    int ChartsOwned, bool LockAcquired);

public interface ICandidateMonitoringScheduler
{
    Task<CandidateMonitoringOutcome> RunOnceAsync(CancellationToken cancellationToken);
}

public interface ICandidateMonitoringReader
{
    Task<CandidateMonitoringStatus> GetStatusAsync(bool schedulerEnabled, CancellationToken cancellationToken);
    Task<CandidateGameMonitoringStatus> GetGameStatusAsync(long universeId, bool schedulerEnabled,
        CancellationToken cancellationToken);
    Task<RetainedQualificationSummary> GetRetainedQualificationAsync(CancellationToken cancellationToken);
}
