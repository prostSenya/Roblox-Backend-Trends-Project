using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Search;

public sealed record ParsedGoogleTrendsImport(
	string PayloadHash,
	string ContextHash,
	string RawCsvSha256,
	GoogleTrendsImportContextDto Context,
	IReadOnlyList<GoogleTrendsImportSeriesDto> Series);
