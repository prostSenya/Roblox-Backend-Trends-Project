namespace Roblox.Trends.Contracts;

public sealed record AnalysisFilterDto(
	long[] UniverseIds,
	string? Mechanic,
	string? Theme);
