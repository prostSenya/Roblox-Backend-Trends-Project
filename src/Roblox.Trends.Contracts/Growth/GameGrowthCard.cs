namespace Roblox.Trends.Application.Growth;

public sealed record GameGrowthCard(
    long UniverseId, DateTime AsOfUtc, string EvidenceScope, string MetadataConsistency,
    string? Name, long? RootPlaceId, IReadOnlyList<string> DiscoverySources,
    long RetainedDiscoveryOrigins, string MonitoringMode, string MonitoringModeReason,
    DateTime? MonitoringRecordedAtUtc, DateTime? NextDueAtUtc,
    GameGrowthReport Growth, GrowthChartSlice CcuChart, GrowthChartSlice VisitsChart,
    double? CcuLastObservationAgeHours, double? VisitsLastObservationAgeHours,
    string CcuFreshness, string VisitsFreshness,
    IReadOnlyList<string> Limitations);
