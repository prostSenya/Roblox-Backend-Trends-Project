using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Search;

public interface IGoogleTrendsImports
{
	Task<BackendResult<GoogleTrendsImportResultDto>> ImportAsync(GoogleTrendsImportRequestDto request, CancellationToken cancellationToken);
	Task<BackendResult<GoogleTrendsImportDto>> GetAsync(Guid id, CancellationToken cancellationToken);
	Task<BackendResult<PagedResult<GoogleTrendsImportSummaryDto>>> ListAsync(PageQuery query, CancellationToken cancellationToken);
}
