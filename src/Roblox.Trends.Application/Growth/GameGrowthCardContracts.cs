namespace Roblox.Trends.Application.Growth;

/// <summary>Server-owned chart data. Raw retained timestamps/values are never interpolated.</summary>
public interface IGameGrowthCardReader
{
    Task<GameGrowthCard?> ReadAsync(long universeId, DateTime asOfUtc, int historyLimit,
        CancellationToken cancellationToken);
}

public sealed record GrowthChartBreak(DateTime OlderAtUtc, DateTime NewerAtUtc,
    double ActualGapHours, string Reason);

public sealed record GrowthChartSlice(GrowthHistoryPage FirstPage,
    IReadOnlyList<GrowthChartBreak> Breaks, bool HasEarlierPage,
    string Completeness, string ContinuationRoute);

public sealed record GameGrowthCard(
    long UniverseId, DateTime AsOfUtc, string EvidenceScope, string MetadataConsistency,
    string? Name, long? RootPlaceId, IReadOnlyList<string> DiscoverySources,
    long RetainedDiscoveryOrigins, string MonitoringMode, string MonitoringModeReason,
    DateTime? MonitoringRecordedAtUtc, DateTime? NextDueAtUtc,
    GameGrowthReport Growth, GrowthChartSlice CcuChart, GrowthChartSlice VisitsChart,
    double? CcuLastObservationAgeHours, double? VisitsLastObservationAgeHours,
    string CcuFreshness, string VisitsFreshness,
    IReadOnlyList<string> Limitations);
