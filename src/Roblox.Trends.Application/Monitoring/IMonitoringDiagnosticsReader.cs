namespace Roblox.Trends.Application.Monitoring;

/// <summary>Read-only retained diagnostics. A profile is the server-configured database,
/// never an arbitrary profile or database selected by an HTTP caller.</summary>
public interface IMonitoringDiagnosticsReader
{
    Task<MonitoringJobsPage> ReadJobsAsync(MonitoringJobsQuery query, CancellationToken cancellationToken);
    Task<MonitoringJobsSummary> ReadJobsSummaryAsync(MonitoringJobsQuery query, CancellationToken cancellationToken);
    Task<MonitoringCatalogCoverage> ReadCoverageAsync(string source, CancellationToken cancellationToken);
    Task<MonitoringRuntimeReport> ReadRuntimeAsync(CancellationToken cancellationToken);
    Task<MonitoringFreshnessPage> ReadObservationFreshnessAsync(MonitoringFreshnessQuery query, CancellationToken cancellationToken);
}
