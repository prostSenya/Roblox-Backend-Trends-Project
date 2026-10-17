using System.Text.Json;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Application.Jobs;

public sealed class ExternalCollectionJobHandler(IEnumerable<ITrendSourceAdapter> adapters, IExternalCollectionStore store, TimeProvider timeProvider)
{
	private static readonly JsonSerializerOptions s_jsonOptions = new(JsonSerializerDefaults.Web);

	public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(lease);
		cancellationToken.ThrowIfCancellationRequested();
		ExternalCollectionJobPayload? request;
		try
		{
			request = JsonSerializer.Deserialize<ExternalCollectionJobPayload>(lease.PayloadJson, s_jsonOptions);
		}
		catch (JsonException)
		{
			throw new JobExecutionException("invalid_external_collection_payload");
		}
		if (lease.JobType != "source_collection" || request is null || request.IsValid() == false || lease.SourceId != request.SourceId)
		{
			throw new JobExecutionException("invalid_external_collection_payload");
		}
		ITrendSourceAdapter adapter = adapters.SingleOrDefault(candidate => candidate.SourceId == request.SourceId)
			?? throw new JobExecutionException("source_not_configured");
		SourceBatch<SourceEntity> discovery = await adapter.DiscoverAsync(
			new DiscoveryRequest(request.Query, request.ExternalEntityIds, request.Limit, null), cancellationToken);
		EnsureAvailable(discovery.Availability, discovery.ReasonCode);
		if (discovery.Items.Count == 0)
		{
			throw new JobExecutionException("external_entities_not_visible_at_source");
		}
		if (discovery.Items.Count > request.Limit || discovery.Items.Any(entity => entity.EntityKind != "video")
			|| discovery.Items.Select(entity => entity.ExternalEntityId).Distinct(StringComparer.Ordinal).Count() != discovery.Items.Count
			|| request.ExternalEntityIds.Length > 0 && discovery.Items.Any(entity => request.ExternalEntityIds.Contains(entity.ExternalEntityId) == false))
		{
			throw new JobExecutionException("invalid_source_response");
		}

		string[] ids = discovery.Items.Select(entity => entity.ExternalEntityId).Order(StringComparer.Ordinal).ToArray();
		if (new ExternalCollectionJobPayload(request.SourceId, ids, null, request.Limit).IsValid() == false)
		{
			throw new JobExecutionException("invalid_source_response");
		}
		DateTime now = timeProvider.GetUtcNow().UtcDateTime;
		var collected = await adapter.CollectAsync(new CollectionRequest(ids, new ObservationWindow(now, now), null, null, null), cancellationToken);
		EnsureAvailable(collected.Availability, collected.ReasonCode);
		if (collected.Items.Count > 1000 || collected.Items.Any(observation => observation.SourceId != request.SourceId
			|| observation.EntityKind != "video" || ids.Contains(observation.ExternalEntityId) == false))
		{
			throw new JobExecutionException("invalid_source_response");
		}
		return await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, request.SourceId, discovery.Items, collected.Items, cancellationToken);
	}

	private static void EnsureAvailable(SourceAvailability availability, string? reason)
	{
		if (availability == SourceAvailability.Available)
		{
			return;
		}
		if (availability == SourceAvailability.Manual)
		{
			throw new JobExecutionException("manual_source_input_required");
		}
		string code = reason is "credentials_not_configured" or "http_client_not_configured" or "invalid_source_configuration"
			or "source_access_denied" or "quota_exceeded" or "invalid_source_request" or "invalid_source_response"
			or "regional_metrics_not_supported" or "source_timeout" or "source_network_error" or "rate_limited"
			or "source_temporarily_unavailable" ? reason : "source_unavailable";
		bool retryable = code is "source_timeout" or "source_network_error" or "rate_limited" or "source_temporarily_unavailable" or "source_unavailable";
		throw new JobExecutionException(code, retryable);
	}
}
