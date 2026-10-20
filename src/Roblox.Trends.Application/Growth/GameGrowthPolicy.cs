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

public interface IGameGrowthReader
{
    Task<GameGrowthReport> GetAsync(long universeId, DateTime asOfUtc, CancellationToken cancellationToken);
    Task<GrowthHistoryPage> HistoryAsync(long universeId, string metric, DateTime asOfUtc,
        DateTime? beforeObservedAtUtc, Guid? beforeId, int limit, CancellationToken cancellationToken);
    Task<GrowthRankingPage> RankAsync(string metric, string sortBy, int days, DateTime asOfUtc,
        int page, int pageSize, CancellationToken cancellationToken);
}
