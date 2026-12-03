using System.Globalization;
using System.Text.Json;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Application.Jobs;

public sealed class CollectionJobHandler(IEnumerable<ITrendSourceAdapter> adapters, IObservationStore observations, TimeProvider timeProvider)
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
	{
		var request = JsonSerializer.Deserialize<CollectionJobPayload>(lease.PayloadJson, s_jsonOptions)
			?? throw new JobExecutionException("invalid_collection_payload");
		if (request.UniverseId <= 0)
		{
			throw new JobExecutionException("invalid_universe_id");
		}

		var adapter = adapters.SingleOrDefault(candidate => candidate.SourceId == lease.SourceId)
			?? throw new JobExecutionException("source_not_configured");
		var externalId = request.UniverseId.ToString(CultureInfo.InvariantCulture);
		// Core facts must be captured before optional metadata calls can consume a permit or signal cooldown.
		var now = timeProvider.GetUtcNow().UtcDateTime;
		var collected = await adapter.CollectAsync(
			new CollectionRequest([externalId], new ObservationWindow(now, now), null, null, null), cancellationToken);
		EnsureAvailable(collected);
		var discovered = await adapter.DiscoverAsync(new DiscoveryRequest(null, [externalId], 1, null), cancellationToken);
		EnsureAvailable(discovered);
		var game = discovered.Items.SingleOrDefault(entity => entity.ExternalEntityId == externalId);
		if (game is null)
		{
			throw new JobExecutionException("game_not_visible_at_source");
		}

		return await observations.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken,
            CreateMetadata(request.UniverseId, game), collected.Items, cancellationToken);
	}

    internal static GameMetadata CreateMetadata(long universeId, SourceEntity game)
    {
		bool versionedMetadata = game.MetadataObservedAtUtc is not null;
		string? gameUrl = versionedMetadata && game.RootPlaceId is > 0
			? $"https://www.roblox.com/games/{game.RootPlaceId.Value.ToString(CultureInfo.InvariantCulture)}" : null;
		return new GameMetadata(universeId, game.RootPlaceId, game.Name, game.DeveloperName ?? string.Empty,
			game.CreatedAtUtc, game.Description, game.MetadataObservedAtUtc, versionedMetadata ? game.UpdatedAtUtc : null,
			gameUrl, versionedMetadata ? game.CreatorId : null, versionedMetadata ? game.CreatorType : null,
			game.MetadataObservedAtUtc, versionedMetadata ? game.MetadataProvenance : null, versionedMetadata ? game.MetadataQuality : null,
			game.IconUrl, game.IconObservedAtUtc, game.IconProvenance);
	}

	internal static void EnsureAvailable<T>(SourceBatch<T> batch)
	{
		if (batch.Availability == SourceAvailability.Available)
		{
			return;
		}

		var retryable = batch.ReasonCode is "rate_limited" or "source_timeout" or "source_unavailable" or "http_error"
			or "source_network_error" or "source_temporarily_unavailable" or "shared_rate_limited" or "shared_budget_unavailable";
		throw new JobExecutionException(batch.ReasonCode ?? "source_unavailable", retryable, batch.RetryNotBeforeUtc);
	}
}
