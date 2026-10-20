namespace Roblox.Trends.Application.Growth;

public sealed record MetricGrowth(string Metric, string Unit, DateTime AsOfUtc,
    DateTime? LatestAtUtc, decimal? LatestValue, string? LatestUnavailableReason,
    GrowthChange? SincePreviousSample, IReadOnlyList<GrowthWindow> Windows);
