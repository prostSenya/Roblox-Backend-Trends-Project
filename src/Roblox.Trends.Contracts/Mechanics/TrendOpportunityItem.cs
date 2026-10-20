namespace Roblox.Trends.Application.Mechanics;

public sealed record TrendOpportunityItem(
    string Label,
    string Priority,
    string SuggestedAction,
    string CurrentSignalStatus,
    string? LastCapturedStage,
    DateTime? LastCapturedDayUtc,
    bool HasComparableConsecutiveCaptures,
    bool NewlyEmergingInReconstructedHistory,
    int TotalGames,
    int EligibleGames,
    int RisingGames,
    int RecentGames,
    int AcceleratingGames,
    int DistinctRisingDeveloperDisplayNames,
    decimal? MedianGrowthPercent,
    decimal? TopPositiveDeltaSharePercent,
    decimal? OpportunityScore,
    string Confidence,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> BlockingReasons,
    IReadOnlyList<string> Cautions);
