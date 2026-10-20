namespace Roblox.Trends.Contracts;

public sealed record RobloxDiscoveryRunSummaryDto(Guid Id, string Status, DateTime StartedAtUtc, DateTime CompletedAtUtc,
	int UniqueGameCount, DateTime PersistedAtUtc, DateTime ExpiresAtUtc);
