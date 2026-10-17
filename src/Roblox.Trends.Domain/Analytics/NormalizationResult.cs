namespace Roblox.Trends.Domain.Analytics;

public sealed record NormalizationResult(
	IReadOnlyDictionary<long, decimal?> Values,
	string? UnavailableReason);
