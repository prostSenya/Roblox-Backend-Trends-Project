using System.Globalization;
using System.Text.Json;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;

namespace Roblox.Trends.Application.Jobs;

/// <summary>Low-frequency metadata companion to independent fast statistics rounds.</summary>
public sealed class CatalogMetadataJobHandler(IEnumerable<ITrendSourceAdapter> adapters,
    IObservationStore observations, IGameMetadataFreshnessReader freshness, TimeProvider clock)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public async Task<bool> ExecuteAsync(JobLease lease, CancellationToken cancellationToken)
    {
        CollectionJobPayload? payload;
        try { payload = JsonSerializer.Deserialize<CollectionJobPayload>(lease.PayloadJson, s_json); }
        catch (JsonException) { throw new JobExecutionException("invalid_collection_payload"); }
        if (lease.JobType != "collection" || lease.SourceId != "roblox" || payload is null || payload.UniverseId <= 0)
            throw new JobExecutionException("invalid_collection_payload");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime? lastObserved = await freshness.GetObservedAtAsync(payload.UniverseId, cancellationToken);
        if (lastObserved >= now.AddHours(-24) && lastObserved <= now)
            return await observations.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, null, [], cancellationToken);

        var adapter = adapters.SingleOrDefault(item => item.SourceId == "roblox")
            ?? throw new JobExecutionException("source_not_configured");
        string id = payload.UniverseId.ToString(CultureInfo.InvariantCulture);
        var result = await adapter.DiscoverAsync(new DiscoveryRequest(null, [id], 1, null), cancellationToken);
        CollectionJobHandler.EnsureAvailable(result);
        var game = result.Items.SingleOrDefault(item => item.ExternalEntityId == id);
        if (game is null) throw new JobExecutionException("game_not_visible_at_source");
        return await observations.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken,
            CollectionJobHandler.CreateMetadata(payload.UniverseId, game), [], cancellationToken);
    }
}
