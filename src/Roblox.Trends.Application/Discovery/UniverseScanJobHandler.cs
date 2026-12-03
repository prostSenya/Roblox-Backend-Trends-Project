using System.Globalization;
using System.Text.Json;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Sources;

namespace Roblox.Trends.Application.Discovery;

public sealed class UniverseScanJobHandler(IUniverseScanSource source, IUniverseScanStore store)
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
	{
		UniverseScanJobPayload request;
		try
		{
			request = JsonSerializer.Deserialize<UniverseScanJobPayload>(lease.PayloadJson, s_json)
				?? throw new ArgumentException("Missing scan payload.");
			request.Validate();
		}
		catch (Exception exception) when (exception is JsonException or ArgumentException)
		{
			throw new JobExecutionException("invalid_universe_scan_payload");
		}
		if (lease.JobType != UniverseScanJobPayload.JobType || lease.SourceId != "roblox")
		{
			throw new JobExecutionException("invalid_universe_scan_payload");
		}

		UniverseScanBatch batch = await source.ReadAsync(request.UniverseIds, cancellationToken);
		if (batch.Availability != SourceAvailability.Available)
		{
			bool retryable = batch.ReasonCode is "rate_limited" or "source_timeout" or "source_unavailable"
				or "source_network_error" or "source_temporarily_unavailable" or "shared_rate_limited"
				or "shared_budget_unavailable";
			throw new JobExecutionException(batch.ReasonCode ?? "source_unavailable", retryable, batch.RetryNotBeforeUtc);
		}

		var requestedIds = request.UniverseIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToHashSet(StringComparer.Ordinal);
		var returnedIds = batch.Entities.Select(entity => entity.ExternalEntityId).ToHashSet(StringComparer.Ordinal);
		if (batch.Entities.Count > request.UniverseIds.Length || returnedIds.Count != batch.Entities.Count
			|| batch.Entities.Any(entity => entity.EntityKind != "game" || !requestedIds.Contains(entity.ExternalEntityId)
				|| entity.MetadataObservedAtUtc is not { Kind: DateTimeKind.Utc } || entity.MetadataQuality != "observed")
			|| batch.Observations.Any(observation => observation.SourceId != "roblox" || observation.EntityKind != "game"
				|| !returnedIds.Contains(observation.ExternalEntityId)))
		{
			throw new JobExecutionException("invalid_universe_scan_response");
		}
		return await store.CommitAsync(lease, request, batch, cancellationToken);
	}
}
