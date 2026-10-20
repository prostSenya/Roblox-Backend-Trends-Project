namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsSearchEvidenceDto(
	string SourceId,
	Guid? ImportId,
	string? ContextHash,
	string? RawCsvSha256,
	string? SourceUrl,
	string? DataQuality,
	string? MetricDefinition,
	string? ImportedBy,
	DateTime? ExportedAtUtc,
	GoogleTrendsImportContextDto? Context,
	GoogleTrendsImportSeriesDto? Series,
	DateTime ComparisonAtUtc,
	DateTime? WindowEndUtc,
	DateTime? CurrentWindowStartUtc,
	DateTime? PreviousWindowStartUtc,
	int CurrentUsablePointCount,
	int PreviousUsablePointCount,
	decimal? InterestMean7d,
	decimal? PreviousMean7d,
	decimal? Delta,
	IReadOnlyList<string> Limitations);
