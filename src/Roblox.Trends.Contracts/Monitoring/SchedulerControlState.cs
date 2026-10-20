namespace Roblox.Trends.Application.Monitoring;

/// <summary>Shared, durable switches for creation of new scheduler work (not cancellation of running jobs).</summary>
public sealed record SchedulerControlState(
    bool ChartsDiscoveryEnabled, bool ChartsMeasurementsEnabled,
    bool CandidateMonitoringEnabled, bool CatalogMaintenanceEnabled,
    long Revision, DateTime UpdatedAtUtc);
