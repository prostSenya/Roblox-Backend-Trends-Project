using Roblox.Trends.Contracts;

namespace Roblox.Trends.Application.Sources;

public interface ITrendSourceAdapter
{
	string SourceId { get; }
	Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken);
	Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken);
}
