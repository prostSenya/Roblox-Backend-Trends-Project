using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>A single fence protects measurements, catalog handoff, lifecycle registration and scan progress.</summary>
public sealed class PostgresUniverseScanStore(TrendsDbContext db, IObservationStore observations,
	IDiscoveryCatalog catalog, IUniverseCandidateRegistry candidates, IJobQueue queue) : IUniverseScanStore
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public async Task<bool> CommitAsync(JobLease lease, UniverseScanJobPayload request,
		UniverseScanBatch batch, CancellationToken cancellationToken)
	{
		request.Validate();
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		if (await JobFence.LockAsync(db, lease.JobId, lease.LeaseToken, cancellationToken) == false)
		{
			return false;
		}
		// Public metadata alone does not prove availability of gameplay measurements.
		// Missing metrics or incomplete metadata keep the identity in the finite recheck
		// set and never start its probation clock. Do not invent a creator name.
		SourceEntity[] available = batch.Entities.Where(entity =>
			!string.IsNullOrWhiteSpace(entity.DeveloperName) && entity.DeveloperName.Length <= 512
			&& !entity.DeveloperName.Contains('\0') && entity.Name.Length <= 512 && !entity.Name.Contains('\0')
			&& batch.Observations.Any(point => point.ExternalEntityId == entity.ExternalEntityId && point.MetricKey == "ccu")
			&& batch.Observations.Any(point => point.ExternalEntityId == entity.ExternalEntityId && point.MetricKey == "visits"))
			.ToArray();
		var origins = new List<DiscoveryOrigin>();
		var found = new List<long>();
		foreach (SourceEntity entity in available)
		{
			long id = long.Parse(entity.ExternalEntityId, NumberStyles.None, CultureInfo.InvariantCulture);
			var metadata = new GameMetadata(id, entity.RootPlaceId, entity.Name, entity.DeveloperName!,
				entity.CreatedAtUtc, entity.Description, entity.MetadataObservedAtUtc, entity.UpdatedAtUtc,
				entity.Url, entity.CreatorId, entity.CreatorType, entity.MetadataObservedAtUtc,
				entity.MetadataProvenance, entity.MetadataQuality);
			var result = await observations.SaveAsync(metadata,
				batch.Observations.Where(point => point.ExternalEntityId == entity.ExternalEntityId).ToArray(), cancellationToken);
			if (result.ConflictKeys.Count > 0)
			{
				throw new InvalidOperationException("Universe scan observations conflict with existing facts.");
			}
			DateTime fetched = entity.MetadataObservedAtUtc!.Value;
			string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
				$"{UniverseScanJobPayload.Version}:{lease.JobId:D}:{id}"))).ToLowerInvariant();
			origins.Add(new DiscoveryOrigin(id, UniverseScanJobPayload.SourceId, key, fetched,
				JsonSerializer.Serialize(new { universeId = id, request.IsRecheck, requestedUniverseIds = request.UniverseIds }, s_json),
				RunId: lease.JobId, WorkId: lease.JobId, GeneratorVersion: UniverseScanJobPayload.Version));
			found.Add(id);
		}
		await catalog.IngestAsync(origins, null, cancellationToken);
		await candidates.RegisterAsync(found, cancellationToken);
		long lastFound = request.IsRecheck || found.Count == 0
			? request.LastFoundUniverseId : Math.Max(request.LastFoundUniverseId, found.Max());
		var checkpoint = new UniverseScanCheckpoint(checked(request.UniverseIds[^1] + 1), lastFound,
			found.Count > 0 ? 0 : Math.Min(100, request.ConsecutiveEmptyBatches + 1),
			request.UniverseIds.Except(found).ToArray());
		await using (var progress = await PostgresCommands.CreateAsync(db, """
			UPDATE jobs SET checkpoint_json=@checkpoint::jsonb
			WHERE job_id=@id AND lease_token=@token AND status='running'
			    AND lease_until_utc > clock_timestamp() AND expires_at_utc > clock_timestamp()
			    AND job_type='universe_scan' AND source_id='roblox'
			""", cancellationToken, ("id", lease.JobId), ("token", lease.LeaseToken),
			("checkpoint", JsonSerializer.Serialize(checkpoint, s_json))))
		{
			if (await progress.ExecuteNonQueryAsync(cancellationToken) != 1)
			{
				return false;
			}
		}
		if (await queue.CompleteAsync(lease.JobId, lease.LeaseToken, null, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}
}
