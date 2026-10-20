namespace Roblox.Trends.Application.Growth;

public sealed record GrowthHistoryPoint(Guid Id, DateTime ObservedAtUtc, decimal Value, DateTime ExpiresAtUtc);
