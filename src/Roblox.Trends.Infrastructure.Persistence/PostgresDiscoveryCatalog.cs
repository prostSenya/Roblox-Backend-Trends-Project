using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Retained facts are immutable. Distinct candidates are an index, not a parent of evidence;
/// observation retention and future eligibility decisions belong to other services.
/// </summary>
public sealed class PostgresDiscoveryCatalog(TrendsDbContext db) : IDiscoveryCatalog
{
	private const int MaximumOriginsPerBatch = 2000;
	private const int MaximumRunReplay = 50;
	private const int MaximumRead = 1000;

	public async Task<int> IngestAsync(IReadOnlyList<DiscoveryOrigin> origins, DateTime? sourceExpiresAtUtc, CancellationToken cancellationToken)
	{
		Validate(origins, sourceExpiresAtUtc);
		if (origins.Count == 0) return 0;

		bool ownsTransaction = db.Database.CurrentTransaction is null;
		await using IDbContextTransaction? transaction = ownsTransaction
			? await db.Database.BeginTransactionAsync(cancellationToken) : null;
		int inserted = await InsertOriginsAsync(origins, sourceExpiresAtUtc, cancellationToken);
		if (transaction is not null) await transaction.CommitAsync(cancellationToken);
		return inserted;
	}

	/// <summary>Imports at most maximumRuns retained immutable Charts runs, including legacy and genre plans.</summary>
	public async Task<int> ImportRetainedChartsAsync(int maximumRuns, CancellationToken cancellationToken)
	{
		if (maximumRuns is < 1 or > MaximumRunReplay) throw new ArgumentOutOfRangeException(nameof(maximumRuns));
		var ids = new List<Guid>();
		await using (var command = await PostgresCommands.CreateAsync(db, """
			SELECT r.id FROM roblox_discovery_runs r
			WHERE r.expires_at_utc > statement_timestamp() AND r.persisted_at_utc <= statement_timestamp()
			AND NOT EXISTS (SELECT 1 FROM discovery_catalog_imports c
			    WHERE c.run_id = r.id AND c.expires_at_utc > statement_timestamp())
			ORDER BY r.persisted_at_utc, r.id LIMIT @maximum
			""", cancellationToken, ("maximum", maximumRuns)))
		await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
		{
			while (await reader.ReadAsync(cancellationToken)) ids.Add(reader.GetGuid(0));
		}

		int imported = 0;
		var runStore = new PostgresRobloxDiscoveryRunStore(db);
		foreach (Guid id in ids)
		{
			RobloxDiscoveryRunDto? run = await runStore.ReadAsync(id, cancellationToken);
			if (run is not null && run.ExpiresAtUtc is { } expiry
				&& await ImportChartsRunAsync(run, expiry, cancellationToken)) imported++;
		}
		return imported;
	}

	/// <summary>Call within the discovery completion transaction or during bounded replay.</summary>
	public async Task<bool> ImportChartsRunAsync(RobloxDiscoveryRunDto run, DateTime runExpiryUtc, CancellationToken cancellationToken)
	{
		if (run.Id == Guid.Empty || run.SourceId != "roblox" || runExpiryUtc.Kind != DateTimeKind.Utc
			|| run.Charts is null || run.Charts.Count > 16 || run.UniverseIds.Count > 2000)
		{
			throw new ArgumentException("Invalid Charts import envelope.", nameof(run));
		}
		var origins = new List<DiscoveryOrigin>();
		foreach (RobloxDiscoveryChartDto chart in run.Charts)
		{
			if (chart.Games is null) throw new ArgumentException("Missing chart games.", nameof(run));
			foreach (RobloxDiscoveryGameDto game in chart.Games)
			{
				DateTime fetched = chart.FetchedAtUtc ?? run.CompletedAtUtc;
				string keyMaterial = $"roblox_charts\n{run.Id:D}\n{chart.SortId}\n{game.UniverseId}";
				string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(keyMaterial))).ToLowerInvariant();
				origins.Add(new DiscoveryOrigin(game.UniverseId, "roblox_charts", key, fetched,
					JsonSerializer.Serialize(new { game.Name, game.RootPlaceId, game.Genre, game.GenreL2,
						game.PlayerCount, game.UpVotes, game.DownVotes, game.IsSponsored,
						chart.Coverage, chart.Status, chart.ReasonCode, chart.SortId, chart.SortGenre,
						chart.Kind, chart.DisplayName, chart.Endpoint, chart.PageCount,
						chart.ContinuationToken, chart.CanConfirmAbsence,
						run.AdapterVersion, run.PlanVersion, run.CatalogVersion,
						FetchedTimeBasis = chart.FetchedAtUtc is null ? "run_completed_at_utc" : "chart_fetched_at_utc" }),
					RunId: run.Id, Position: game.Position,
					RequestedContextJson: JsonSerializer.Serialize(new { run.Country, run.Device, SortId = chart.SortId }),
					AppliedContextJson: chart.AppliedFilters is null ? null : JsonSerializer.Serialize(new { Filters = chart.AppliedFilters })));
			}
		}
		Validate(origins, runExpiryUtc);
		bool ownsTransaction = db.Database.CurrentTransaction is null;
		await using IDbContextTransaction? transaction = ownsTransaction
			? await db.Database.BeginTransactionAsync(cancellationToken) : null;
		await using var mark = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_catalog_imports (run_id, origin_count, persisted_at_utc, expires_at_utc)
			SELECT @run_id, @origin_count, statement_timestamp(), LEAST(statement_timestamp() + INTERVAL '1080 hours', @expiry)
			WHERE @expiry > statement_timestamp()
			ON CONFLICT (run_id) DO NOTHING
			""", cancellationToken, ("run_id", run.Id), ("origin_count", origins.Count), ("expiry", runExpiryUtc));
		if (await mark.ExecuteNonQueryAsync(cancellationToken) == 0) return false;
		await InsertOriginsAsync(origins, runExpiryUtc, cancellationToken);
		if (transaction is not null) await transaction.CommitAsync(cancellationToken);
		return true;
	}

	public async Task<IReadOnlyList<DiscoveryCandidate>> ListCandidatesAsync(int limit, long? afterUniverseId, CancellationToken cancellationToken)
	{
		if (limit is < 1 or > MaximumRead || afterUniverseId is <= 0)
			throw new ArgumentOutOfRangeException(nameof(limit));
		var output = new List<DiscoveryCandidate>();
		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH facts AS (
			    SELECT universe_id, MIN(fetched_at_utc) AS first_seen,
			        MAX(fetched_at_utc) AS last_seen, MIN(persisted_at_utc) AS first_evidence_persisted,
			        COUNT(*) AS origin_count
			    FROM discovery_origins
			    WHERE expires_at_utc > statement_timestamp() AND persisted_at_utc <= statement_timestamp()
			        AND universe_id > @after_id
			    GROUP BY universe_id ORDER BY universe_id LIMIT @limit
			)
			SELECT f.universe_id, f.first_seen, f.last_seen, f.first_evidence_persisted,
			    CASE WHEN c.expires_at_utc > statement_timestamp() THEN c.persisted_at_utc ELSE NULL END,
			    f.origin_count
			FROM facts f LEFT JOIN discovery_candidates c ON c.universe_id = f.universe_id
			ORDER BY f.universe_id
			""", cancellationToken, ("after_id", afterUniverseId ?? 0), ("limit", limit));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			output.Add(new DiscoveryCandidate(reader.GetInt64(0), reader.GetDateTime(1), reader.GetDateTime(2),
				reader.GetDateTime(3), reader.IsDBNull(4) ? null : reader.GetDateTime(4), reader.GetInt64(5)));
		}
		return output;
	}

	public async Task<DiscoveryCatalogCounts> CountAsync(DateTime fromUtc, DateTime untilUtc, CancellationToken cancellationToken)
	{
		if (fromUtc.Kind != DateTimeKind.Utc || untilUtc.Kind != DateTimeKind.Utc || fromUtc >= untilUtc
			|| untilUtc > db.RetentionNowUtc.AddMinutes(1)) throw new ArgumentOutOfRangeException(nameof(fromUtc));
		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH seen AS (
			    SELECT universe_id, MIN(fetched_at_utc) AS first_seen
			    FROM discovery_origins
			    WHERE expires_at_utc > statement_timestamp() AND persisted_at_utc <= statement_timestamp()
			    GROUP BY universe_id
			)
			SELECT COUNT(*), COUNT(*) FILTER (WHERE first_seen >= @start AND first_seen < @end) FROM seen
			""", cancellationToken, ("start", fromUtc), ("end", untilUtc));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		await reader.ReadAsync(cancellationToken);
		return new DiscoveryCatalogCounts(reader.GetInt64(0), reader.GetInt64(1), fromUtc, untilUtc);
	}

	public async Task<IReadOnlyList<DiscoveryOrigin>> GetOriginsAsync(long universeId, int limit, CancellationToken cancellationToken)
	{
		if (universeId <= 0 || limit is < 1 or > MaximumRead) throw new ArgumentOutOfRangeException(nameof(limit));
		var origins = new List<DiscoveryOrigin>();
		await using var command = await PostgresCommands.CreateAsync(db, """
			SELECT source_id, origin_key, fetched_at_utc, evidence_json::text, run_id, work_id, query_text,
			    generator_version, seed_universe_id, path_json::text, depth, position,
			    requested_context_json::text, applied_context_json::text
			FROM discovery_origins
			WHERE universe_id = @universe_id AND expires_at_utc > statement_timestamp()
			    AND persisted_at_utc <= statement_timestamp()
			ORDER BY fetched_at_utc DESC, origin_key LIMIT @limit
			""", cancellationToken, ("universe_id", universeId), ("limit", limit));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		while (await reader.ReadAsync(cancellationToken))
		{
			origins.Add(new DiscoveryOrigin(universeId, reader.GetString(0), reader.GetString(1), reader.GetDateTime(2),
				reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetGuid(4),
				reader.IsDBNull(5) ? null : reader.GetGuid(5), reader.IsDBNull(6) ? null : reader.GetString(6),
				reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetInt64(8),
				reader.IsDBNull(9) ? null : reader.GetString(9), reader.IsDBNull(10) ? null : reader.GetInt32(10),
				reader.IsDBNull(11) ? null : reader.GetInt32(11), reader.IsDBNull(12) ? null : reader.GetString(12),
				reader.IsDBNull(13) ? null : reader.GetString(13)));
		}
		return origins;
	}

	private async Task<int> InsertOriginsAsync(IReadOnlyList<DiscoveryOrigin> origins, DateTime? expiryUtc, CancellationToken cancellationToken)
	{
		if (origins.Count == 0) return 0;
		string payload = JsonSerializer.Serialize(origins.Select(origin => new
		{
			universe_id = origin.UniverseId, source_id = origin.SourceId, origin_key = origin.OriginKey,
			fetched_at_utc = origin.FetchedAtUtc, run_id = origin.RunId, work_id = origin.WorkId,
			query_text = origin.QueryText, generator_version = origin.GeneratorVersion,
			seed_universe_id = origin.SeedUniverseId, path_json = ParseJson(origin.PathJson),
			depth = origin.Depth, position = origin.Position,
			requested_context_json = ParseJson(origin.RequestedContextJson),
			applied_context_json = ParseJson(origin.AppliedContextJson),
			evidence_json = ParseJson(origin.EvidenceJson)
		}));

		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH payload AS (
			    SELECT * FROM jsonb_to_recordset(@payload::jsonb) AS value (
			        universe_id bigint, source_id text, origin_key text, fetched_at_utc timestamptz,
			        run_id uuid, work_id uuid, query_text text, generator_version text, seed_universe_id bigint,
			        path_json jsonb, depth integer, position integer,
			        requested_context_json jsonb, applied_context_json jsonb, evidence_json jsonb)
			), imported AS (
			    INSERT INTO discovery_origins (origin_key, universe_id, source_id, run_id, work_id,
			        query_text, generator_version, seed_universe_id, path_json, depth, position,
			        requested_context_json, applied_context_json, evidence_json,
			        fetched_at_utc, persisted_at_utc, expires_at_utc)
			    SELECT origin_key, universe_id, source_id, run_id, work_id,
			        query_text, generator_version, seed_universe_id, path_json, depth, position,
			        requested_context_json, applied_context_json, evidence_json,
			        fetched_at_utc, statement_timestamp(),
			        LEAST(statement_timestamp() + INTERVAL '1080 hours',
			            fetched_at_utc + INTERVAL '1080 hours', COALESCE(@expiry, statement_timestamp() + INTERVAL '1080 hours'))
			    FROM payload WHERE fetched_at_utc <= statement_timestamp()
			        AND fetched_at_utc + INTERVAL '1080 hours' > statement_timestamp()
			        AND COALESCE(@expiry, statement_timestamp() + INTERVAL '1080 hours') > statement_timestamp()
			    ON CONFLICT (origin_key) DO NOTHING
			    RETURNING universe_id
			)
			SELECT COUNT(*) FROM imported
			""", cancellationToken, ("payload", payload), ("expiry", expiryUtc));
		int inserted = Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
		// An expired identity is physically removed before a new incarnation is inserted.
		// Never update old persisted_at_utc/expires_at_utc to extend a previous row.
		long[] ids = origins.Select(origin => origin.UniverseId).Distinct().ToArray();
		await using (var cleanup = await PostgresCommands.CreateAsync(db, """
			DELETE FROM discovery_candidates WHERE universe_id = ANY(@ids)
			    AND expires_at_utc <= statement_timestamp()
			""", cancellationToken, ("ids", ids)))
		{
			await cleanup.ExecuteNonQueryAsync(cancellationToken);
		}
		string[] keys = origins.Select(origin => origin.OriginKey).ToArray();
		await using (var candidates = await PostgresCommands.CreateAsync(db, """
			INSERT INTO discovery_candidates (universe_id, persisted_at_utc, expires_at_utc)
			SELECT DISTINCT universe_id, statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours'
			FROM discovery_origins WHERE origin_key = ANY(@keys::character(64)[])
			    AND expires_at_utc > statement_timestamp()
			ORDER BY universe_id
			ON CONFLICT (universe_id) DO NOTHING
			""", cancellationToken, ("keys", keys)))
		{
			await candidates.ExecuteNonQueryAsync(cancellationToken);
		}
		return inserted;
	}

	private static JsonElement? ParseJson(string? json) => json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);

	private static void Validate(IReadOnlyList<DiscoveryOrigin> origins, DateTime? expiry)
	{
		ArgumentNullException.ThrowIfNull(origins);
		if (origins.Count > MaximumOriginsPerBatch || expiry is { Kind: not DateTimeKind.Utc })
			throw new ArgumentException("Discovery batch size or expiry is invalid.", nameof(origins));
		foreach (DiscoveryOrigin origin in origins)
		{
			if (origin is null || string.IsNullOrEmpty(origin.OriginKey) || string.IsNullOrEmpty(origin.EvidenceJson)
				|| origin.UniverseId <= 0 || origin.RunId == Guid.Empty || origin.WorkId == Guid.Empty
				|| origin.SourceId is not ("roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer" or "roblox_universe_scan")
				|| origin.OriginKey.Length != 64 || origin.OriginKey.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
				|| origin.FetchedAtUtc.Kind != DateTimeKind.Utc || origin.QueryText?.Length > 512 || origin.GeneratorVersion?.Length > 128
				|| origin.SeedUniverseId is <= 0 || origin.Depth is < 0 or > 32 || origin.Position is < 1 or > 100000
				|| origin.EvidenceJson.Length > 16384 || origin.PathJson?.Length > 8192
				|| origin.RequestedContextJson?.Length > 8192 || origin.AppliedContextJson?.Length > 8192)
				throw new ArgumentException("Invalid source-neutral discovery origin.", nameof(origins));
			try
			{
				ValidateJson(origin.EvidenceJson);
				if (origin.PathJson is not null) ValidateJson(origin.PathJson);
				if (origin.RequestedContextJson is not null) ValidateJson(origin.RequestedContextJson);
				if (origin.AppliedContextJson is not null) ValidateJson(origin.AppliedContextJson);
			}
			catch (JsonException exception)
			{
				throw new ArgumentException("Invalid discovery JSON evidence.", nameof(origins), exception);
			}
		}
	}

	private static void ValidateJson(string json)
	{
		using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
	}
}
