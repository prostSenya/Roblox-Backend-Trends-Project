namespace Roblox.Trends.Application.Monitoring;

public sealed record ChartsScheduleOutcome(
    int TrackedGames, int EnqueuedMeasurements, bool DiscoveryEnqueued,
    int UnverifiableAbsences, bool CapacityReached);

public interface IChartsMonitoringScheduler
{
    Task<ChartsScheduleOutcome> RunOnceAsync(CancellationToken cancellationToken);

    // Existing test doubles and callers remain source-compatible.
    Task<ChartsScheduleOutcome> RunOnceAsync(bool enableDiscovery, bool enableMeasurements,
        CancellationToken cancellationToken)
    {
        if (enableDiscovery && enableMeasurements) return RunOnceAsync(cancellationToken);
        throw new NotSupportedException("Scheduler does not support independent Charts switches.");
    }
}

public sealed record ChartsMonitoringStatus(
    string PolicyVersion, DateTime CheckedAtUtc,
    DateTime CurrentMeasurementSlotUtc, DateTime NextMeasurementSlotUtc,
    DateTime CurrentDiscoverySlotUtc, DateTime NextDiscoverySlotUtc,
    int TrackedGames, int UnknownAbsenceGames, int PendingMeasurements,
    int FailedMeasurements, DateTime? LatestSuccessfulMeasurementUtc,
    DateTime? LatestDiscoveryUtc, string? LatestDiscoveryStatus,
    bool CapacityReached);

public interface IChartsMonitoringReader
{
    Task<ChartsMonitoringStatus> GetStatusAsync(CancellationToken cancellationToken);
}
