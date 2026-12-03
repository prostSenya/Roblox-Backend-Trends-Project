namespace Roblox.Trends.Application.Monitoring;

public interface ICatalogStatisticsScheduler
{
    Task<CatalogStatisticsOutcome> RunOnceAsync(bool chartsMeasurementsEnabled,
        bool candidateMonitoringEnabled, CancellationToken cancellationToken);
}

public sealed record CatalogStatisticsOutcome(int ConsideredGames, int ScheduledBatches, bool LockAcquired);
