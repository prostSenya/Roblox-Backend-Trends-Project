using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Persistence;

public interface IExternalCollectionStore
{
	Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, string sourceId, IReadOnlyList<SourceEntity> entities,
		IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken);
}
