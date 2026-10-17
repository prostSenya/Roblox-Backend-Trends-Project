namespace Roblox.Trends.Contracts;

public sealed record GoogleTrendsImportSummaryDto(
	Guid Id,
	string ContextHash,
	string RawCsvSha256,
	string ImportedBy,
	DateTime ExportedAtUtc,
	int SeriesCount,
	int PointCount,
	DateTime PersistedAtUtc,
	DateTime ExpiresAtUtc);
