using System.Globalization;
using System.Text.Json;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Application.Jobs;

/// <summary>Collects current facts in one provider request without title, icon or discovery calls.</summary>
public sealed class CatalogStatisticsJobHandler(IEnumerable<ITrendSourceAdapter> adapters,
    IObservationStore observations, TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
    {
        CatalogStatisticsJobPayload? request;
        try { request = JsonSerializer.Deserialize<CatalogStatisticsJobPayload>(lease.PayloadJson, s_json); }
        catch (JsonException) { throw new JobExecutionException("invalid_statistics_payload"); }
        if (lease.JobType != CatalogStatisticsJobPayload.JobType || lease.SourceId != "roblox"
            || request?.UniverseIds is not { Length: > 0 and <= CatalogStatisticsJobPayload.MaximumBatchSize } ids
            || ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Length)
            throw new JobExecutionException("invalid_statistics_payload");

        var adapter = adapters.SingleOrDefault(candidate => candidate.SourceId == "roblox")
            ?? throw new JobExecutionException("source_not_configured");
        string[] externalIds = ids.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        var collected = await adapter.CollectAsync(new CollectionRequest(externalIds,
            new ObservationWindow(now, now), null, null, null), cancellationToken);
        if (collected.Availability != SourceAvailability.Available)
        {
            bool retryable = collected.ReasonCode is "rate_limited" or "source_timeout" or "source_unavailable"
                or "http_error" or "source_network_error" or "source_temporarily_unavailable"
                or "shared_rate_limited" or "shared_budget_unavailable";
            throw new JobExecutionException(collected.ReasonCode ?? "source_unavailable", retryable,
                collected.RetryNotBeforeUtc);
        }
        // An omitted universe remains unknown. Never manufacture a zero or accept unrelated identities.
        if (collected.Items.Any(item => item.SourceId != "roblox" || item.EntityKind != "game"
            || !externalIds.Contains(item.ExternalEntityId, StringComparer.Ordinal)))
            throw new JobExecutionException("invalid_statistics_response");
        return await observations.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, null,
            collected.Items, cancellationToken);
    }
}
