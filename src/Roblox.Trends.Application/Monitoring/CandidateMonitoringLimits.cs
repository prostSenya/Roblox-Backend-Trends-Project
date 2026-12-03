namespace Roblox.Trends.Application.Monitoring;

/// <summary>Bounded scheduler throughput; observation cadence and qualification policy are unchanged.</summary>
public sealed record CandidateMonitoringLimits(
    int MaximumJobsPerTick = CandidateObservationPolicy.MaximumJobsPerSchedulerTick,
    int MaximumCandidatesPerTick = CandidateObservationPolicy.MaximumCandidatesPerSchedulerTick)
{
    public static CandidateMonitoringLimits Default { get; } = new();

    public void Validate()
    {
        if (MaximumJobsPerTick is < 1 or > 64)
            throw new ArgumentOutOfRangeException(nameof(MaximumJobsPerTick), "Candidate jobs per tick must be between 1 and 64.");
        if (MaximumCandidatesPerTick is < 1 or > 256)
            throw new ArgumentOutOfRangeException(nameof(MaximumCandidatesPerTick), "Candidates per tick must be between 1 and 256.");
        if (MaximumCandidatesPerTick < MaximumJobsPerTick)
            throw new ArgumentException("Candidate scan limit must be at least the job limit.", nameof(MaximumCandidatesPerTick));
    }
}
