namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportContextDto(
	DateTime RangeStartUtc,
	DateTime RangeEndUtc,
	string Region,
	string TimeZone,
	string SearchProperty,
	int CategoryId,
	bool ComparisonConfirmed);
