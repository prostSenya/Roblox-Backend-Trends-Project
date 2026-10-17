using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.Wordstat;

public sealed class WordstatSourceAdapter : ITrendSourceAdapter
{
	public string SourceId => "wordstat";

	public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(new SourceBatch<SourceEntity>(
			SourceAvailability.Manual, [], null, "permitted_automatic_access_not_configured"));
	}

	public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		cancellationToken.ThrowIfCancellationRequested();
		return Task.FromResult(new SourceBatch<ObservationDto>(
			SourceAvailability.Manual, [], null, "permitted_automatic_access_not_configured"));
	}
}
