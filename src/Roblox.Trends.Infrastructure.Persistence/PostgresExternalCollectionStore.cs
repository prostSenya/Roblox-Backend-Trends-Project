using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresExternalCollectionStore(TrendsDbContext db) : IExternalCollectionStore
{
	public async Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, string sourceId, IReadOnlyList<SourceEntity> entities,
		IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken)
	{
		Validate(sourceId, entities, observations);
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		if (await JobFence.LockAsync(db, jobId, leaseToken, cancellationToken) == false)
		{
			return false;
		}
		foreach (SourceEntity supplied in entities)
		{
			// PostgreSQL timestamps have microsecond precision; compare replays at that same precision.
			SourceEntity entity = supplied with { CreatedAtUtc = ToPostgresPrecision(supplied.CreatedAtUtc),
				MetadataObservedAtUtc = ToPostgresPrecision(supplied.MetadataObservedAtUtc) };
			Guid id = new(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { sourceId, entity.EntityKind, entity.ExternalEntityId })))[..16]);
			await using var delete = await PostgresCommands.CreateAsync(db,
				"DELETE FROM external_entities WHERE id = @id AND expires_at_utc <= statement_timestamp()", cancellationToken, ("id", id));
			await delete.ExecuteNonQueryAsync(cancellationToken);
			await using var upsert = await PostgresCommands.CreateAsync(db, """
				INSERT INTO external_entities (id, source_id, external_entity_id, entity_kind, title, url,
				    published_at_utc, channel_id, metadata_observed_at_utc, metadata_provenance, persisted_at_utc, expires_at_utc)
				VALUES (@id, @source, @external, @kind, @title, @url, @published::timestamptz, @channel::text,
				    @observed::timestamptz, @provenance::text, statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')
				ON CONFLICT (source_id, entity_kind, external_entity_id) DO UPDATE SET title = EXCLUDED.title, url = EXCLUDED.url,
				    published_at_utc = EXCLUDED.published_at_utc, channel_id = EXCLUDED.channel_id,
				    metadata_observed_at_utc = EXCLUDED.metadata_observed_at_utc, metadata_provenance = EXCLUDED.metadata_provenance
				WHERE external_entities.metadata_observed_at_utc IS NULL
				    OR EXCLUDED.metadata_observed_at_utc > external_entities.metadata_observed_at_utc
				""", cancellationToken, ("id", id), ("source", sourceId), ("external", entity.ExternalEntityId),
				("kind", entity.EntityKind), ("title", entity.Name), ("url", entity.Url), ("published", entity.CreatedAtUtc),
				("channel", entity.ChannelId), ("observed", entity.MetadataObservedAtUtc), ("provenance", entity.MetadataProvenance));
			if (await upsert.ExecuteNonQueryAsync(cancellationToken) == 0 && entity.MetadataObservedAtUtc is not null)
			{
				var existing = await db.ExternalEntities.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.Id == id, cancellationToken);
				if (existing.MetadataObservedAtUtc == entity.MetadataObservedAtUtc && (existing.Title != entity.Name || existing.Url != entity.Url
					|| existing.PublishedAtUtc != entity.CreatedAtUtc || existing.ChannelId != entity.ChannelId || existing.MetadataProvenance != entity.MetadataProvenance))
				{
					throw new JobExecutionException("external_metadata_identity_conflict");
				}
			}
		}
		var result = await new PostgresObservationStore(db).SaveAsync(null, observations, cancellationToken);
		if (result.ConflictKeys.Count > 0)
		{
			throw new JobExecutionException("observation_identity_conflict");
		}
		if (await new PostgresJobQueue(db).CompleteAsync(jobId, leaseToken, null, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}

	private static DateTime? ToPostgresPrecision(DateTime? value) => value is null ? null
		: new DateTime(value.Value.Ticks / 10 * 10, DateTimeKind.Utc);

	private static void Validate(string sourceId, IReadOnlyList<SourceEntity> entities, IReadOnlyList<ObservationDto> observations)
	{
		ArgumentNullException.ThrowIfNull(entities);
		ArgumentNullException.ThrowIfNull(observations);
		if (sourceId != "youtube" || entities.Count > 100 || observations.Count > 1000)
		{
			throw new ArgumentException("invalid_external_collection_batch");
		}
		var ids = new HashSet<string>(StringComparer.Ordinal);
		foreach (SourceEntity entity in entities)
		{
			if (entity.CreatedAtUtc is { Kind: not DateTimeKind.Utc } || entity.MetadataObservedAtUtc is { Kind: not DateTimeKind.Utc }
				|| entity.MetadataObservedAtUtc > DateTime.UtcNow || entity.ChannelId is not null && (string.IsNullOrWhiteSpace(entity.ChannelId)
					|| entity.ChannelId.Length > 128 || entity.ChannelId.Any(char.IsControl))
				|| entity.MetadataProvenance is not null && (string.IsNullOrWhiteSpace(entity.MetadataProvenance)
					|| entity.MetadataProvenance.Length > 2048 || entity.MetadataProvenance.Any(char.IsControl))
				|| entity.MetadataObservedAtUtc is null && (entity.ChannelId is not null || entity.MetadataProvenance is not null))
			{
				throw new ArgumentException("invalid_external_collection_metadata", nameof(entities));
			}
			if (entity.EntityKind != "video" || string.IsNullOrWhiteSpace(entity.Name) || entity.Name.Length > 512
				|| new ExternalCollectionJobPayload(sourceId, [entity.ExternalEntityId], null, 1).IsValid() == false
				|| ids.Add(entity.ExternalEntityId) == false || entity.Url is not null && (entity.Url.Length > 2048
					|| Uri.TryCreate(entity.Url, UriKind.Absolute, out Uri? uri) == false || uri.Scheme != Uri.UriSchemeHttps))
			{
				throw new ArgumentException("invalid_external_collection_entity", nameof(entities));
			}
		}
		foreach (ObservationDto observation in observations)
		{
			if (observation.SourceId != sourceId || observation.EntityKind != "video" || ids.Contains(observation.ExternalEntityId) == false
				|| observation.MetricKey is not ("views" or "likes" or "comments") || observation.UnitScale != "count"
				|| observation.Value < 0 || decimal.Truncate(observation.Value) != observation.Value
				|| observation.Region is not null || observation.Language is not null || observation.WindowStartUtc != observation.WindowEndUtc
				|| observation.ObservedAtUtc != observation.WindowEndUtc || observation.DataQuality != "observed")
			{
				throw new ArgumentException("invalid_external_collection_observation", nameof(observations));
			}
		}
	}
}
