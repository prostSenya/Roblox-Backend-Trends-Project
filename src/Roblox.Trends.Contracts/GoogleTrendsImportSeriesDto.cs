namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportSeriesDto(
	int ColumnIndex,
	string Header,
	long UniverseId,
	string QueryKind,
	string Query,
	DateTime? GamePersistedAtUtc,
	IReadOnlyList<GoogleTrendsImportPointDto> Points);
