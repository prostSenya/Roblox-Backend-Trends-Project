using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Application.Monitoring;

public sealed record MonitoredGameItem(long UniverseId, long? RootPlaceId, string? Name,
    IReadOnlyList<string> DiscoverySources, long RetainedOriginCount,
    DateTime FirstRetainedSeenAtUtc, DateTime LastDiscoverySeenAtUtc,
    DateTime? LastRetainedMeasurementAtUtc, string MeasurementState,
    string MonitoringMode, string MonitoringModeReason, DateTime? NextDueAtUtc,
    string Qualification, string QualificationReason, string QualificationPolicyVersion,
    MonitoredGameMetric Ccu, MonitoredGameMetric Visits);
