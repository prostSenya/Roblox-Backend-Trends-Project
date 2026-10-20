namespace Roblox.Trends.Application.Growth;

/// <summary>
/// Proposed, independently versioned policy for six-hour snapshot monitoring.
/// Does not affect the historical 15-minute analysis policy or retention.
/// Thresholds are provisional until Task 19 acceptance.
/// </summary>
public static class GameGrowthPolicy
{
    public const string Version = "roblox-growth-observation-v1-draft";
    public const int MaximumLatestAgeHours = 8;
    public const int BaselineToleranceHours = 3;
    public const int MaximumSampleGapHours = 9;
    public const int SlotHours = 6;
    public const decimal MinimumSlotCoverage = 0.75m;
    public static readonly int[] PeriodsInDays = [1, 3, 7];
    public static TimeSpan MaximumLatestAge => TimeSpan.FromHours(MaximumLatestAgeHours);
    public static TimeSpan BaselineTolerance => TimeSpan.FromHours(BaselineToleranceHours);
}

public sealed record GrowthPoint(DateTime ObservedAtUtc, decimal Value);

public sealed record GrowthChange(DateTime FromUtc, DateTime UntilUtc, double ActualHours,
    decimal FromValue, decimal UntilValue, decimal Difference, decimal? Percent,
    string? PercentUnavailableReason);

public sealed record GrowthWindow(
    int Days, string Status, string? Reason,
    DateTime TargetStartUtc, DateTime? ActualStartUtc, DateTime? ActualEndUtc,
    double? ActualDurationHours, int Samples, int ExpectedSlots, int CoveredSlots,
    decimal Coverage, decimal? SampledMean,
    GrowthChange? Change, decimal? VisitsPerDay,
    decimal? PreviousVisitsPerDay, decimal? VisitsRateChangePercent,
    string? VisitsRateChangeUnavailableReason);

public sealed record MetricGrowth(string Metric, string Unit, DateTime AsOfUtc,
    DateTime? LatestAtUtc, decimal? LatestValue, string? LatestUnavailableReason,
    GrowthChange? SincePreviousSample, IReadOnlyList<GrowthWindow> Windows);

public sealed record GameGrowthReport(long UniverseId, string PolicyVersion, DateTime AsOfUtc,
    MetricGrowth Ccu, MetricGrowth Visits,
    string QualificationStatus, string QualificationReason, GrowthQualification? Qualification = null);

public sealed record GrowthHistoryPoint(Guid Id, DateTime ObservedAtUtc, decimal Value, DateTime ExpiresAtUtc);
public sealed record GrowthHistoryPage(long UniverseId, string Metric, string Unit, DateTime AsOfUtc,
    IReadOnlyList<GrowthHistoryPoint> Items, DateTime? NextBeforeObservedAtUtc,
    Guid? NextBeforeId, string PolicyVersion);

public sealed record GrowthRankingItem(long UniverseId, decimal Score, DateTime? LatestAtUtc,
    GrowthWindow Window);
public sealed record GrowthRankingPage(string Metric, string SortBy, int Days, string PolicyVersion,
    DateTime AsOfUtc, string Scope, string Status, int CohortSize, int RankableCount,
    int UnrankableCount, int Page, int PageSize, IReadOnlyList<GrowthRankingItem> Items);

public interface IGameGrowthReader
{
    Task<GameGrowthReport> GetAsync(long universeId, DateTime asOfUtc, CancellationToken cancellationToken);
    Task<GrowthHistoryPage> HistoryAsync(long universeId, string metric, DateTime asOfUtc,
        DateTime? beforeObservedAtUtc, Guid? beforeId, int limit, CancellationToken cancellationToken);
    Task<GrowthRankingPage> RankAsync(string metric, string sortBy, int days, DateTime asOfUtc,
        int page, int pageSize, CancellationToken cancellationToken);
}
