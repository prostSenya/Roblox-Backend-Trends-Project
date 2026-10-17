using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Search;

public interface IGoogleTrendsCsvParser
{
	BackendResult<ParsedGoogleTrendsImport> Parse(GoogleTrendsImportRequestDto request, DateTime nowUtc);
}
