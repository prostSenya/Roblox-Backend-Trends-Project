namespace Roblox.Trends.Application.Monitoring;

public sealed record SchedulerControlUpdate(
    bool ChartsDiscoveryEnabled, bool ChartsMeasurementsEnabled,
    bool CandidateMonitoringEnabled, bool CatalogMaintenanceEnabled,
    long ExpectedRevision);
