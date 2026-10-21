using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresObservationStore(TrendsDbContext db) : IObservationStore
{
	public async Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(observations);
		if (observations.Count > 1000)
		{
			throw new ArgumentOutOfRangeException(nameof(observations));
		}
		foreach (var observation in observations)
		{
			Validate(observation);
		}
		await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
		if (game is not null)
		{
			game = game with { MetadataObservedAtUtc = Precision(game.MetadataObservedAtUtc), IconObservedAtUtc = Precision(game.IconObservedAtUtc),
				CreatedAtUtc = Precision(game.CreatedAtUtc), UpdatedAtUtc = Precision(game.UpdatedAtUtc) };
			ArgumentOutOfRangeException.ThrowIfNegativeOrZero(game.UniverseId);
			ValidateText(game.Name, nameof(game.Name), 512);
			ValidateText(game.DeveloperName, nameof(game.DeveloperName), 512);
			if (game.Description is { Length: > 4096 } || game.DescriptionObservedAtUtc is { Kind: not DateTimeKind.Utc })
			{
				throw new ArgumentException("Invalid description metadata.", nameof(game));
			}
			if (game.CreatedAtUtc is { Kind: not DateTimeKind.Utc })
			{
				throw new ArgumentException("Metadata dates must use UTC.", nameof(game));
			}
			ValidateMetadata(game);
			await using var delete = await PostgresCommands.CreateAsync(db,
				"DELETE FROM games WHERE universe_id = @id AND expires_at_utc <= statement_timestamp()", cancellationToken, ("id", game.UniverseId));
			await delete.ExecuteNonQueryAsync(cancellationToken);
			// Serialize metadata changes for this Universe ID before invalidating evidence.
			await using (var metadataLock = await PostgresCommands.CreateAsync(db,
				"SELECT universe_id FROM games WHERE universe_id = @id FOR UPDATE", cancellationToken, ("id", game.UniverseId)))
			{
				await metadataLock.ExecuteScalarAsync(cancellationToken);
			}
			await using (var invalidate = await PostgresCommands.CreateAsync(db, """
				UPDATE classifications SET evidence_current = FALSE
				WHERE target_kind = 'game' AND target_id = @target AND evidence_current = TRUE
				  AND EXISTS (SELECT 1 FROM games WHERE universe_id=@id
				    AND (metadata_observed_at_utc IS NULL OR @metadataObserved::timestamptz > metadata_observed_at_utc))
				  AND (
				    source = 'title-phrases-v1' AND EXISTS (
				      SELECT 1 FROM games WHERE universe_id = @id AND name IS DISTINCT FROM @name)
				    OR source = 'description-phrases-v1' AND @description::text IS NOT NULL AND EXISTS (
				      SELECT 1 FROM games WHERE universe_id = @id AND description IS DISTINCT FROM @description::text)
				    OR label_type IN ('owner_group','origin_group','social_format') AND EXISTS (
				      SELECT 1 FROM games WHERE universe_id = @id
				      AND (metadata_observed_at_utc IS NULL OR @metadataObserved::timestamptz > metadata_observed_at_utc)
				      AND (name IS DISTINCT FROM @name OR creator_id IS DISTINCT FROM @creatorId::bigint OR creator_type IS DISTINCT FROM @creatorType::text
				        OR (@description::text IS NOT NULL AND description IS DISTINCT FROM @description::text)
				        OR updated_at_utc IS DISTINCT FROM @updated::timestamptz))
				  )
				""", cancellationToken, ("target", game.UniverseId.ToString(CultureInfo.InvariantCulture)),
				("id", game.UniverseId), ("name", game.Name), ("description", game.Description),
				("metadataObserved", game.MetadataObservedAtUtc), ("creatorId", game.CreatorId), ("creatorType", game.CreatorType), ("updated", game.UpdatedAtUtc)))
			{
				await invalidate.ExecuteNonQueryAsync(cancellationToken);
			}
			await using var upsert = await PostgresCommands.CreateAsync(db, """
				INSERT INTO games (universe_id, root_place_id, name, developer_name, created_at_utc,
				    description, description_observed_at_utc, description_provenance,
				    updated_at_utc,game_url,creator_id,creator_type,metadata_observed_at_utc,metadata_provenance,metadata_quality,
				    first_seen_at_utc, persisted_at_utc, expires_at_utc)
				VALUES (@id, @place::bigint, @name, @developer, @created::timestamptz,
				    @description::text, CASE WHEN @description::text IS NULL THEN NULL ELSE COALESCE(@observed::timestamptz, statement_timestamp()) END,
				    CASE WHEN @description::text IS NULL THEN NULL ELSE 'roblox-games-v1' END,
				    @updated::timestamptz,@gameUrl::text,@creatorId::bigint,@creatorType::text,@metadataObserved::timestamptz,@metadataProvenance::text,@quality::text,
				    statement_timestamp(), statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')
				ON CONFLICT (universe_id) DO UPDATE SET root_place_id = EXCLUDED.root_place_id, name = EXCLUDED.name,
				    developer_name = EXCLUDED.developer_name, created_at_utc = EXCLUDED.created_at_utc,
				    updated_at_utc=EXCLUDED.updated_at_utc, game_url=EXCLUDED.game_url, creator_id=EXCLUDED.creator_id,
				    creator_type=EXCLUDED.creator_type,metadata_observed_at_utc=EXCLUDED.metadata_observed_at_utc,
				    metadata_provenance=EXCLUDED.metadata_provenance,metadata_quality=EXCLUDED.metadata_quality,
				    description_observed_at_utc = CASE WHEN EXCLUDED.description IS NOT NULL
				      AND games.description IS DISTINCT FROM EXCLUDED.description THEN EXCLUDED.description_observed_at_utc
				      ELSE games.description_observed_at_utc END,
				    description_provenance = CASE WHEN EXCLUDED.description IS NOT NULL
				      AND games.description IS DISTINCT FROM EXCLUDED.description THEN EXCLUDED.description_provenance
				      ELSE games.description_provenance END,
				    description = COALESCE(EXCLUDED.description, games.description)
				WHERE games.metadata_observed_at_utc IS NULL OR EXCLUDED.metadata_observed_at_utc > games.metadata_observed_at_utc
				""", cancellationToken, ("id", game.UniverseId), ("place", game.RootPlaceId), ("name", game.Name),
				("developer", game.DeveloperName), ("created", game.CreatedAtUtc), ("description", game.Description),
				("observed", game.DescriptionObservedAtUtc), ("updated", game.UpdatedAtUtc), ("gameUrl", game.GameUrl),
				("creatorId", game.CreatorId), ("creatorType", game.CreatorType), ("metadataObserved", game.MetadataObservedAtUtc),
				("metadataProvenance", game.MetadataProvenance), ("quality", game.MetadataQuality));
			if (await upsert.ExecuteNonQueryAsync(cancellationToken) == 0 && game.MetadataObservedAtUtc is not null)
			{
				var existing = await db.Games.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.UniverseId == game.UniverseId, cancellationToken);
				if (existing.MetadataObservedAtUtc == game.MetadataObservedAtUtc && (existing.Name != game.Name
					|| existing.RootPlaceId != game.RootPlaceId || existing.DeveloperName != game.DeveloperName || existing.CreatedAtUtc != game.CreatedAtUtc
					|| existing.UpdatedAtUtc != game.UpdatedAtUtc || existing.GameUrl != game.GameUrl || existing.CreatorId != game.CreatorId
					|| existing.CreatorType != game.CreatorType || existing.MetadataProvenance != game.MetadataProvenance
					|| existing.MetadataQuality != game.MetadataQuality || game.Description is not null && existing.Description != game.Description))
				{
					throw new InvalidOperationException("game_metadata_identity_conflict");
				}
			}
			if (game.IconUrl is not null)
			{
				await using var icon = await PostgresCommands.CreateAsync(db, """
					UPDATE games SET icon_url=@url,icon_observed_at_utc=@observed,icon_provenance=@provenance
					WHERE universe_id=@id AND (icon_observed_at_utc IS NULL OR icon_observed_at_utc < @observed)
					""", cancellationToken, ("id", game.UniverseId), ("url", game.IconUrl), ("observed", game.IconObservedAtUtc), ("provenance", game.IconProvenance));
				if (await icon.ExecuteNonQueryAsync(cancellationToken) == 0)
				{
					var existing = await db.Games.IgnoreQueryFilters().AsNoTracking().SingleAsync(row => row.UniverseId == game.UniverseId, cancellationToken);
					if (existing.IconObservedAtUtc == game.IconObservedAtUtc && (existing.IconUrl != game.IconUrl || existing.IconProvenance != game.IconProvenance))
					{
						throw new InvalidOperationException("game_icon_identity_conflict");
					}
				}
			}
		}

		var inserted = 0;
		var duplicates = 0;
		var conflicts = new List<string>();
		foreach (var observation in observations)
		{
			var semanticKey = Hash([observation.SourceId, observation.EntityKind, observation.ExternalEntityId, observation.MetricKey,
				observation.UnitScale, Instant(observation.WindowStartUtc), Instant(observation.WindowEndUtc), Instant(observation.ObservedAtUtc), observation.Region, observation.Language]);
			var payloadHash = Hash([semanticKey, observation.Value.ToString("G29", CultureInfo.InvariantCulture), observation.DataQuality,
				observation.Provenance, observation.AdapterVersion]);
			var isGame = observation.EntityKind == "game";
			object entityId;
			if (isGame)
			{
				if (long.TryParse(observation.ExternalEntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var universeId) == false || universeId <= 0)
				{
					throw new ArgumentException("Game observations require a positive numeric Universe ID.", nameof(observations));
				}
				entityId = universeId;
			}
			else
			{
				entityId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[] { observation.SourceId, observation.EntityKind, observation.ExternalEntityId })))[..16]);
				await using var entity = await PostgresCommands.CreateAsync(db, """
					INSERT INTO external_entities (id, source_id, external_entity_id, entity_kind, title, persisted_at_utc, expires_at_utc)
					VALUES (@id, @source, @external, @kind, '', statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')
					ON CONFLICT (source_id, entity_kind, external_entity_id) DO NOTHING
					""", cancellationToken, ("id", entityId), ("source", observation.SourceId), ("external", observation.ExternalEntityId), ("kind", observation.EntityKind));
				await entity.ExecuteNonQueryAsync(cancellationToken);
			}
			var table = isGame ? "game_observations" : "external_observations";
			var entityColumn = isGame ? "universe_id" : "entity_id";
			await using var command = await PostgresCommands.CreateAsync(db, $"""
				INSERT INTO {table} (id, {entityColumn}, semantic_key, payload_hash, source_id, external_entity_id, entity_kind,
				    metric_key, value, unit_scale, window_start_utc, window_end_utc, observed_at_utc, collected_at_utc,
				    region, language, data_quality, provenance, adapter_version, persisted_at_utc, expires_at_utc)
				VALUES (@id, @entity, @key, @hash, @source, @external, @kind, @metric, @value, @unit, @start, @end,
				    @observed, @collected, @region, @language, @quality, @provenance, @version, statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')
				ON CONFLICT (semantic_key) DO NOTHING
				""", cancellationToken, ("id", Guid.NewGuid()), ("entity", entityId), ("key", semanticKey), ("hash", payloadHash),
				("source", observation.SourceId), ("external", observation.ExternalEntityId), ("kind", observation.EntityKind), ("metric", observation.MetricKey),
				("value", observation.Value), ("unit", observation.UnitScale), ("start", observation.WindowStartUtc), ("end", observation.WindowEndUtc),
				("observed", observation.ObservedAtUtc), ("collected", observation.CollectedAtUtc), ("region", observation.Region), ("language", observation.Language),
				("quality", observation.DataQuality), ("provenance", observation.Provenance), ("version", observation.AdapterVersion));
			if (await command.ExecuteNonQueryAsync(cancellationToken) == 1)
			{
				inserted++;
				continue;
			}
			await using var read = await PostgresCommands.CreateAsync(db, $"SELECT payload_hash FROM {table} WHERE semantic_key = @key", cancellationToken, ("key", semanticKey));
			if ((string?)await read.ExecuteScalarAsync(cancellationToken) == payloadHash)
			{
				duplicates++;
			}
			else
			{
				conflicts.Add(semanticKey);
			}
		}
		if (transaction is not null)
		{
			await transaction.CommitAsync(cancellationToken);
		}
		return new(inserted, duplicates, conflicts);
	}

	public async Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken)
	{
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		if (await JobFence.LockAsync(db, jobId, leaseToken, cancellationToken) == false)
		{
			return false;
		}
		var result = await SaveAsync(game, observations, cancellationToken);
		if (result.ConflictKeys.Count > 0)
		{
			throw new InvalidOperationException("Observation identity conflicts with an existing payload.");
		}
		if (await new PostgresJobQueue(db).CompleteAsync(jobId, leaseToken, null, cancellationToken) == false)
		{
			return false;
		}
		await transaction.CommitAsync(cancellationToken);
		return true;
	}

	private static string Instant(DateTime value) => (value.Ticks / 10).ToString(CultureInfo.InvariantCulture);
	private static string Hash(string?[] values) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));
	private static DateTime? Precision(DateTime? value) => value is null ? null : new(value.Value.Ticks / 10 * 10, value.Value.Kind);

	private static void ValidateMetadata(GameMetadata game)
	{
		DateTime now = DateTime.UtcNow;
		bool invalidTimestamp = game.UpdatedAtUtc is { Kind: not DateTimeKind.Utc }
			|| game.MetadataObservedAtUtc is { Kind: not DateTimeKind.Utc } || game.IconObservedAtUtc is { Kind: not DateTimeKind.Utc }
			|| game.MetadataObservedAtUtc > now || game.IconObservedAtUtc > now;
		bool invalidCreator = (game.CreatorId is null) != (game.CreatorType is null)
			|| game.CreatorId is <= 0 || game.CreatorType is not (null or "User" or "Group");
		bool missingObservation = game.MetadataObservedAtUtc is null && (game.UpdatedAtUtc is not null || game.CreatorId is not null
			|| game.GameUrl is not null || game.MetadataProvenance is not null || game.MetadataQuality is not null);
		if (invalidTimestamp || invalidCreator || missingObservation || IsBoundedProvenance(game.MetadataProvenance) == false
			|| game.MetadataQuality is not (null or "observed" or "manual"))
		{
			throw new ArgumentException("Invalid official game metadata.", nameof(game));
		}
		if (game.GameUrl is not null && (game.RootPlaceId is not > 0
			|| game.GameUrl != $"https://www.roblox.com/games/{game.RootPlaceId.Value.ToString(CultureInfo.InvariantCulture)}"))
		{
			throw new ArgumentException("Invalid canonical game URL.", nameof(game));
		}
		if (IsValidIconMetadata(game) == false)
		{
			throw new ArgumentException("Invalid observed icon metadata.", nameof(game));
		}
	}

	private static bool IsBoundedProvenance(string? value) => value is null
		|| value is { Length: > 0 and <= 2048 } && value.Any(char.IsControl) == false;

	private static bool IsValidIconMetadata(GameMetadata game)
	{
		if (game.IconUrl is null)
		{
			return game.IconObservedAtUtc is null && game.IconProvenance is null;
		}
		return game.IconObservedAtUtc is not null && game.IconProvenance is not null
			&& IsBoundedProvenance(game.IconProvenance) && game.IconUrl.Length <= 2048 && game.IconUrl.Any(char.IsControl) == false
			&& Uri.TryCreate(game.IconUrl, UriKind.Absolute, out Uri? icon) && icon.Scheme == Uri.UriSchemeHttps
			&& icon.IsDefaultPort && icon.UserInfo.Length == 0
			&& (icon.Host == "rbxcdn.com" || icon.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase));
	}

	private static void Validate(ObservationDto observation)
	{
		ArgumentNullException.ThrowIfNull(observation);
		ValidateText(observation.SourceId, nameof(observation.SourceId), 64);
		ValidateText(observation.ExternalEntityId, nameof(observation.ExternalEntityId), 256);
		ValidateText(observation.EntityKind, nameof(observation.EntityKind), 64);
		ValidateText(observation.MetricKey, nameof(observation.MetricKey), 128);
		ValidateText(observation.UnitScale, nameof(observation.UnitScale), 128);
		ValidateText(observation.DataQuality, nameof(observation.DataQuality), 128);
		ValidateText(observation.Provenance, nameof(observation.Provenance), 8192);
		ValidateText(observation.AdapterVersion, nameof(observation.AdapterVersion), 128);
		if (new[] { observation.WindowStartUtc, observation.WindowEndUtc, observation.ObservedAtUtc, observation.CollectedAtUtc }.Any(time => time.Kind != DateTimeKind.Utc)
			|| observation.WindowStartUtc > observation.WindowEndUtc || observation.Region?.Length > 64 || observation.Language?.Length > 64)
		{
			throw new ArgumentException("Observation dimensions and UTC measurement window must be valid.", nameof(observation));
		}
	}

	private static void ValidateText(string value, string name, int maximum)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
		if (value.Length > maximum)
		{
			throw new ArgumentOutOfRangeException(name);
		}
	}
}
