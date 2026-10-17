using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Persistence;

public interface IExternalObservationReader
{
	Task<BackendResult<PagedResult<ExternalObservationListItemDto>>> ReadAsync(string sourceId, PageQuery pagination,
		string? externalEntityId, CancellationToken cancellationToken);
}
