namespace Roblox.Trends.Application.Monitoring;

/// <summary>Shared, durable switches for creation of new scheduler work (not cancellation of running jobs).</summary>
public sealed record SchedulerControlState(
    bool ChartsDiscoveryEnabled, bool ChartsMeasurementsEnabled,
    bool CandidateMonitoringEnabled, bool CatalogMaintenanceEnabled,
    long Revision, DateTime UpdatedAtUtc);

public sealed record SchedulerControlUpdate(
    bool ChartsDiscoveryEnabled, bool ChartsMeasurementsEnabled,
    bool CandidateMonitoringEnabled, bool CatalogMaintenanceEnabled,
    long ExpectedRevision);

public interface ISchedulerControlStore
{
    Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken);
    /// <summary>Returns null if the expected revision no longer matches.</summary>
    Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken);
}
