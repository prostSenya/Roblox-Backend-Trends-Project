namespace Roblox.Trends.Application.Growth;

public sealed record GrowthHistoryPage(long UniverseId, string Metric, string Unit, DateTime AsOfUtc,
    IReadOnlyList<GrowthHistoryPoint> Items, DateTime? NextBeforeObservedAtUtc,
    Guid? NextBeforeId, string PolicyVersion);
