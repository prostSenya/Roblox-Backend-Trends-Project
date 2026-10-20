namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportRequestDto(
	Guid ImportId,
	string CsvText,
	string SourceUrl,
	DateTime ExportedAtUtc,
	string ImportedBy,
	bool? LastBucketIsPartial,
	GoogleTrendsImportContextDto Context,
	GoogleTrendsImportSeriesRequestDto[] Series);
