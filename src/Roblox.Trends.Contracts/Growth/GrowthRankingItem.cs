namespace Roblox.Trends.Application.Growth;

public sealed record GrowthRankingItem(long UniverseId, decimal Score, DateTime? LatestAtUtc,
    GrowthWindow Window);
