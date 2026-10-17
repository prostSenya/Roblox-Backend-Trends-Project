namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportPointDto(
	DateTime WindowStartUtc,
	DateTime WindowEndUtc,
	decimal? IndexValue,
	string RawValue,
	string ValueKind,
	bool IsPartial);
