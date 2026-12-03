using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed record ResearchCatalogGame(long UniverseId, long? RootPlaceId, string? Name,
    string? Description, string? Genre, long? CreatorId, string? CreatorType, string? DeveloperName,
    DateTime? CreatedAtUtc, DateTime? MetadataObservedAtUtc, DateTime FirstSeenUtc, DateTime LastDiscoveredUtc,
    string? Mode, string Qualification, string QualificationReason, string? StoredMonitoringReason,
    string? QualificationPolicyVersion, DateTime? QualificationSnapshotUtc, string[] AcceptedLabels, string[] CensusSources,
    IReadOnlyList<DiagnosticObservation> Observations, DateTime? LastCcuObservedAtUtc = null,
    DateTime? LastVisitsObservedAtUtc = null, DateTime? UpdatedAtUtc = null);
public sealed record ResearchReadSummary(string Version, string Scope, DateTime AsOfUtc,
    DateTime VisibilityUtc, DateTime HistoryStartUtc, DateTime CarryStartUtc, int Games, int Pages,
    long Observations, JsonElement CatalogPlan, JsonElement ObservationPlan);

/// <summary>Streaming, bounded operator read in one repeatable-read snapshot. No API registration.</summary>
public sealed class PostgresAnalyticsResearchReader(TrendsDbContext db)
{
    public const int MaximumObservationsPerGame = 50000;
    public const int PageSize = 100;
    public const int MaximumGames = 100000;
    private const string CatalogSql = """
        WITH tracked AS (
            SELECT universe_id,'discovery_origin' AS census_source,persisted_at_utc AS tracked_at FROM discovery_origins
                WHERE universe_id > @cursor AND expires_at_utc > @visible AND persisted_at_utc <= @asof AND fetched_at_utc <= @asof
            UNION ALL SELECT universe_id,'game_metadata',persisted_at_utc FROM games
                WHERE universe_id > @cursor AND expires_at_utc > @visible AND persisted_at_utc <= @asof
            UNION ALL SELECT universe_id,'chart_tracking',persisted_at_utc FROM roblox_chart_tracking_snapshots
                WHERE universe_id > @cursor AND expires_at_utc > @visible AND persisted_at_utc <= @asof
            UNION ALL SELECT universe_id,'universe_scan_candidate',persisted_at_utc FROM universe_scan_candidates
                WHERE universe_id > @cursor AND expires_at_utc > @visible AND persisted_at_utc <= @asof
        ), census AS (
            SELECT universe_id,array_agg(DISTINCT census_source ORDER BY census_source) AS sources,
                min(tracked_at) AS first_tracked,max(tracked_at) AS last_tracked FROM tracked
            GROUP BY universe_id ORDER BY universe_id LIMIT 100
        ), corpus AS (
            SELECT census.*,o.first_seen,o.last_seen,o.evidence_name,o.genre FROM census LEFT JOIN LATERAL (
            SELECT min(fetched_at_utc) AS first_seen,max(fetched_at_utc) AS last_seen,
                max(nullif(evidence_json->>'Name','')) AS evidence_name,
                max(nullif(evidence_json->>'Genre','')) AS genre
            FROM discovery_origins WHERE universe_id=census.universe_id AND expires_at_utc > @visible
                AND persisted_at_utc <= @asof AND fetched_at_utc <= @asof
            )o ON true
        )
        SELECT c.universe_id,g.root_place_id,coalesce(nullif(g.name,''),c.evidence_name),g.description,c.genre,
            g.creator_id,g.creator_type,g.developer_name,g.created_at_utc,g.metadata_observed_at_utc,
            coalesce(c.first_seen,g.first_seen_at_utc,c.first_tracked),coalesce(c.last_seen,c.last_tracked),
            s.mode,s.qualification_status,s.reason,s.qualification_policy_version,s.persisted_at_utc,
            EXISTS(SELECT 1 FROM game_observations o WHERE o.universe_id=c.universe_id
                AND o.source_id='roblox' AND o.entity_kind='game' AND o.metric_key IN ('ccu','visits')
                AND o.data_quality='observed' AND o.expires_at_utc > @visible
                AND o.observed_at_utc BETWEEN @fresh AND @asof),
            ARRAY(SELECT DISTINCT cl.label_type || ':' || cl.label_value FROM classifications cl
                WHERE cl.target_kind='game' AND cl.target_id=c.universe_id::text
                    AND cl.status='accepted' AND cl.evidence_current AND cl.label_type IN ('mechanic','theme')
                    AND cl.expires_at_utc > @visible AND cl.persisted_at_utc <= @asof
                ORDER BY 1),c.sources,
            (SELECT o.observed_at_utc FROM game_observations o WHERE o.universe_id=c.universe_id
                AND o.metric_key='ccu' AND o.unit_scale='concurrent_players' AND o.source_id='roblox'
                AND o.entity_kind='game' AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                AND o.window_start_utc=o.observed_at_utc AND o.window_end_utc=o.observed_at_utc
                AND o.value>=0 AND o.value=trunc(o.value) AND o.expires_at_utc>@visible
                AND o.persisted_at_utc<=@asof AND o.observed_at_utc<=@asof ORDER BY o.observed_at_utc DESC,o.id DESC LIMIT 1),
            (SELECT o.observed_at_utc FROM game_observations o WHERE o.universe_id=c.universe_id
                AND o.metric_key='visits' AND o.unit_scale='count' AND o.source_id='roblox'
                AND o.entity_kind='game' AND o.data_quality='observed' AND o.region IS NULL AND o.language IS NULL
                AND o.window_start_utc=o.observed_at_utc AND o.window_end_utc=o.observed_at_utc
                AND o.value>=0 AND o.value=trunc(o.value) AND o.expires_at_utc>@visible
                AND o.persisted_at_utc<=@asof AND o.observed_at_utc<=@asof ORDER BY o.observed_at_utc DESC,o.id DESC LIMIT 1),g.updated_at_utc
        FROM corpus c LEFT JOIN games g ON g.universe_id=c.universe_id
            AND g.expires_at_utc > @visible AND g.persisted_at_utc <= @asof
        LEFT JOIN LATERAL(SELECT * FROM candidate_monitor_snapshots m WHERE m.universe_id=c.universe_id
            AND m.expires_at_utc > @visible AND m.persisted_at_utc <= @asof
            ORDER BY m.persisted_at_utc DESC,m.id DESC LIMIT 1)s ON true ORDER BY c.universe_id
        """;
    private const string ObservationSql = """
        SELECT id,universe_id,observed_at_utc,metric_key,value,unit_scale,data_quality,persisted_at_utc,adapter_version
        FROM game_observations WHERE universe_id=@id AND observed_at_utc BETWEEN @carry_start AND @asof
            AND persisted_at_utc <= @asof AND expires_at_utc > @visible
            AND source_id='roblox' AND entity_kind='game' AND data_quality='observed'
            AND ((metric_key='ccu' AND unit_scale='concurrent_players') OR (metric_key='visits' AND unit_scale='count'))
            AND region IS NULL AND language IS NULL AND window_start_utc=observed_at_utc
            AND window_end_utc=observed_at_utc AND value >= 0 AND value=trunc(value)
        ORDER BY observed_at_utc,id LIMIT 50001
        """;

    public async Task<ResearchReadSummary> ReadAsync(DateTime asOfUtc, TimeSpan maximumCarry,
        Func<ResearchCatalogGame, CancellationToken, Task> consume, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(consume);
        if (asOfUtc.Kind != DateTimeKind.Utc || asOfUtc > db.RetentionNowUtc
            || asOfUtc < DateTime.UnixEpoch.AddDays(15) || maximumCarry <= TimeSpan.Zero || maximumCarry > TimeSpan.FromDays(1))
            throw new ArgumentException("Use a nonfuture UTC as-of and explicit max carry >0 and <=24h.");
        if (db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("Research read requires its own read-only snapshot transaction.");
        DateTime visible = db.RetentionNowUtc;
        DateTime start = asOfUtc.AddDays(-14);
        DateTime carryStart = start - maximumCarry;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY; SET LOCAL statement_timeout='10s'; SET LOCAL lock_timeout='1s'; SET LOCAL jit=off;", cancellationToken);
        long cursor = 0;
        int games = 0, pages = 0;
        long observationCount = 0;
        JsonElement catalogPlan = default, observationPlan = default;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = new List<ResearchCatalogGame>();
            await using (var command = await PostgresCommands.CreateAsync(db, CatalogSql, cancellationToken,
                ("cursor", cursor), ("visible", visible), ("asof", asOfUtc),
                ("fresh", asOfUtc.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours))))
            {
                command.CommandTimeout = 10;
                if (pages == 0) catalogPlan = await ExplainAsync(command, cancellationToken);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    string? Text(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
                    DateTime? Date(int index) => reader.IsDBNull(index) ? null : reader.GetDateTime(index);
                    DateTime? snapshot = Date(16);
                    string reason = snapshot is null ? "missing_retained_snapshot"
                        : snapshot < asOfUtc.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours) ? "stale_snapshot"
                        : Text(15) != GameQualificationPolicy.Version ? "version_mismatch"
                        : !reader.GetBoolean(17) ? "no_fresh_observation"
                        : Text(13) == "undetermined" ? "stored_undetermined" : "current";
                    page.Add(new(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
                        Text(2), Text(3), Text(4), reader.IsDBNull(5) ? null : reader.GetInt64(5), Text(6), Text(7),
                        Date(8), Date(9), reader.GetDateTime(10), reader.GetDateTime(11), Text(12),
                        reason is "current" or "stored_undetermined" ? Text(13)! : "undetermined", reason,
                        Text(14), Text(15), snapshot, reader.GetFieldValue<string[]>(18), reader.GetFieldValue<string[]>(19), [],
                        Date(20), Date(21), Date(22)));
                }
            }
            if (page.Count == 0) break;
            pages++;
            foreach (var game in page)
            {
                if (++games > MaximumGames) throw new InvalidOperationException("Catalog capacity exceeded; no complete export can be published.");
                var observations = new List<DiagnosticObservation>();
                await using (var command = await PostgresCommands.CreateAsync(db, ObservationSql, cancellationToken,
                    ("id", game.UniverseId), ("carry_start", carryStart), ("asof", asOfUtc), ("visible", visible)))
                {
                    command.CommandTimeout = 10;
                    if (observationPlan.ValueKind == JsonValueKind.Undefined)
                        observationPlan = await ExplainAsync(command, cancellationToken);
                    await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken))
                        observations.Add(new(reader.GetGuid(0), reader.GetInt64(1), reader.GetDateTime(2), reader.GetString(3),
                            reader.GetDecimal(4), reader.GetString(5), reader.GetString(6), reader.GetDateTime(7), reader.GetString(8)));
                }
                if (observations.Count > MaximumObservationsPerGame)
                    throw new InvalidOperationException($"Observation capacity exceeded for UniverseId {game.UniverseId}; no complete export can be published.");
                observationCount += observations.Count;
                await consume(game with { Observations = observations }, cancellationToken);
                cursor = game.UniverseId;
            }
        }
        await transaction.CommitAsync(cancellationToken);
        using var empty = JsonDocument.Parse("[]");
        return new("analytics-research-export-v1", "distinct_retained_origins_games_chart_tracking_scan_candidates_no_ccu_or_eligibility_filter_current_metadata_snapshot",
            asOfUtc, visible, start, carryStart, games, pages, observationCount,
            catalogPlan.ValueKind == JsonValueKind.Undefined ? empty.RootElement.Clone() : catalogPlan,
            observationPlan.ValueKind == JsonValueKind.Undefined ? empty.RootElement.Clone() : observationPlan);
    }

    private static async Task<JsonElement> ExplainAsync(Npgsql.NpgsqlCommand command, CancellationToken cancellationToken)
    {
        string select = command.CommandText;
        command.CommandText = "EXPLAIN (FORMAT JSON) " + select;
        using var document = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(cancellationToken))!);
        command.CommandText = select;
        return document.RootElement.Clone();
    }
}
