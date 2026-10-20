namespace Roblox.Trends.Application.Growth;

public sealed record GrowthChartSlice(GrowthHistoryPage FirstPage,
    IReadOnlyList<GrowthChartBreak> Breaks, bool HasEarlierPage,
    string Completeness, string ContinuationRoute);
