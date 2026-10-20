namespace Roblox.Trends.Application.Monitoring;

public sealed record ChartsMonitoringStatus(
    string PolicyVersion, DateTime CheckedAtUtc,
    DateTime CurrentMeasurementSlotUtc, DateTime NextMeasurementSlotUtc,
    DateTime CurrentDiscoverySlotUtc, DateTime NextDiscoverySlotUtc,
    int TrackedGames, int UnknownAbsenceGames, int PendingMeasurements,
    int FailedMeasurements, DateTime? LatestSuccessfulMeasurementUtc,
    DateTime? LatestDiscoveryUtc, string? LatestDiscoveryStatus,
    bool CapacityReached);
