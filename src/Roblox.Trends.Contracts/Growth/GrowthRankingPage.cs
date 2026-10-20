namespace Roblox.Trends.Application.Growth;

public sealed record GrowthRankingPage(string Metric, string SortBy, int Days, string PolicyVersion,
    DateTime AsOfUtc, string Scope, string Status, int CohortSize, int RankableCount,
    int UnrankableCount, int Page, int PageSize, IReadOnlyList<GrowthRankingItem> Items);
