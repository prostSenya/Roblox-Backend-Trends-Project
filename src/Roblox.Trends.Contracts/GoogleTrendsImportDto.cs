namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportDto(
	Guid Id,
	string SourceId,
	string DataQuality,
	string MetricDefinition,
	string ContextHash,
	string RawCsvSha256,
	string SourceUrl,
	DateTime ExportedAtUtc,
	string ImportedBy,
	GoogleTrendsImportContextDto Context,
	IReadOnlyList<GoogleTrendsImportSeriesDto> Series,
	DateTime PersistedAtUtc,
	DateTime ExpiresAtUtc);
