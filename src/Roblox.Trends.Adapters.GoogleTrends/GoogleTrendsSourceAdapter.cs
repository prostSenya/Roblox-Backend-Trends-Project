using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Adapters.GoogleTrends;

public sealed class GoogleTrendsSourceAdapter : ITrendSourceAdapter
{
	public string SourceId => "google_trends";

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
