namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportSeriesRequestDto(
	int ColumnIndex,
	string Header,
	long UniverseId,
	string QueryKind,
	string Query);
