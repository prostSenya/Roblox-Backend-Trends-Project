using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Persistence;

public interface IObservationStore
{
	Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken);
	Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken);
}
