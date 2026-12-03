using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// A bounded, SQL-filtered/keyset browse over retained discovery facts. The cursor pins
/// ingest/observation cutoffs; the mutable games metadata table is not versioned and is
/// explicitly excluded from strict cross-request snapshot guarantees.
/// </summary>
public sealed class PostgresMonitoredGamesReader(TrendsDbContext db, TimeProvider clock) : IMonitoredGamesReader
{
    private static readonly TimeSpan CursorLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan HistoryHorizon = TimeSpan.FromDays(15);
    private const int MaximumSearchLength = 80;
    private const string Scope = "retained_discovery_origins_with_valid_evidence";

    public async Task<MonitoredGamesPage> BrowseAsync(MonitoredGamesQuery query,
        CancellationToken cancellationToken)
    {
        Validate(query);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        string signature = QuerySignature(query);
        CursorState? cursor = DecodeCursor(query.Cursor);
        if (cursor is not null && (cursor.Version != 1 || cursor.Signature != signature
            || cursor.UniverseId <= 0 || cursor.AsOfUtc.Kind != DateTimeKind.Utc
            || cursor.AsOfUtc > now.AddSeconds(1)))
            throw new ArgumentException("Invalid or mismatched monitored-games cursor.");
        if (cursor is not null && now >= cursor.AsOfUtc.Add(CursorLifetime))
            throw new MonitoredGamesCursorExpiredException();
        DateTime asOfUtc = cursor?.AsOfUtc ?? now;
        DateTime evidenceFloor = asOfUtc.Add(CursorLifetime);
        DateTime freshAfter = asOfUtc.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours);

        // Every retained immutable origin and observation contributing to the snapshot
        // is guaranteed to survive until the cursor expires. Newly ingested facts are
        // excluded by persisted_at_utc <= asOfUtc.
        const string sql = """
            WITH retained AS (
                SELECT o.universe_id, MIN(o.fetched_at_utc) AS first_seen,
                    MAX(o.fetched_at_utc) AS last_seen, COUNT(*)::bigint AS origins,
                    ARRAY_AGG(DISTINCT o.source_id ORDER BY o.source_id) AS sources,
                    MAX(NULLIF(o.evidence_json->>'Name', '')) AS evidence_name
                FROM discovery_origins o
                WHERE o.expires_at_utc > @floor
                    AND o.persisted_at_utc <= @as_of AND o.fetched_at_utc <= @as_of
                    AND (@source = 'all' OR o.source_id = @source)
                GROUP BY o.universe_id
            ), visible AS (
                SELECT r.*, g.root_place_id, COALESCE(NULLIF(g.name,''), r.evidence_name) AS game_name,
                    ccu.value AS ccu_value, ccu.observed_at_utc AS ccu_at,
                    visits.value AS visits_value, visits.observed_at_utc AS visits_at,
                    GREATEST(ccu.observed_at_utc, visits.observed_at_utc) AS measured_at,
                    CASE WHEN eligibility.universe_id IS NULL THEN NULL
                        WHEN eligibility.scan_trial_active IS TRUE THEN 'active'
                        ELSE cm.mode END AS mode,
                    CASE WHEN eligibility.universe_id IS NULL THEN 'not_eligible_for_monitoring'
                        WHEN eligibility.scan_trial_active IS TRUE THEN 'universe_scan_trial_kept_active'
                        ELSE cm.reason END AS mode_reason,
                    CASE WHEN eligibility.universe_id IS NULL THEN NULL
                        ELSE cm.next_due_at_utc END AS next_due_at_utc, cm.qualification_status,
                    cm.qualification_policy_version, cm.persisted_at_utc AS qualified_at
                FROM retained r
                LEFT JOIN universe_candidate_eligibility eligibility ON eligibility.universe_id = r.universe_id
                LEFT JOIN games g ON g.universe_id = r.universe_id AND g.expires_at_utc > @floor
                LEFT JOIN LATERAL (
                    SELECT o.value, o.observed_at_utc FROM game_observations o
                    WHERE o.universe_id = r.universe_id AND o.source_id = 'roblox'
                        AND o.entity_kind = 'game' AND o.metric_key = 'ccu'
                        AND o.unit_scale = 'concurrent_players' AND o.data_quality = 'observed'
                        AND o.region IS NULL AND o.language IS NULL
                        AND o.window_start_utc = o.observed_at_utc
                        AND o.window_end_utc = o.observed_at_utc
                        AND o.value >= 0 AND o.value = TRUNC(o.value)
                        AND o.observed_at_utc <= @as_of AND o.persisted_at_utc <= @as_of
                        AND o.expires_at_utc > @floor
                    ORDER BY o.observed_at_utc DESC, o.id DESC LIMIT 1
                ) ccu ON true
                LEFT JOIN LATERAL (
                    SELECT o.value, o.observed_at_utc FROM game_observations o
                    WHERE o.universe_id = r.universe_id AND o.source_id = 'roblox'
                        AND o.entity_kind = 'game' AND o.metric_key = 'visits'
                        AND o.unit_scale = 'count' AND o.data_quality = 'observed'
                        AND o.region IS NULL AND o.language IS NULL
                        AND o.window_start_utc = o.observed_at_utc
                        AND o.window_end_utc = o.observed_at_utc
                        AND o.value >= 0 AND o.value = TRUNC(o.value)
                        AND o.observed_at_utc <= @as_of AND o.persisted_at_utc <= @as_of
                        AND o.expires_at_utc > @floor
                    ORDER BY o.observed_at_utc DESC, o.id DESC LIMIT 1
                ) visits ON true
                LEFT JOIN LATERAL (
                    SELECT mode, reason, next_due_at_utc, qualification_status,
                        qualification_policy_version, persisted_at_utc
                    FROM candidate_monitor_snapshots c
                    WHERE c.universe_id = r.universe_id AND c.expires_at_utc > @floor
                        AND c.persisted_at_utc <= @as_of
                    ORDER BY c.persisted_at_utc DESC, c.id DESC LIMIT 1
                ) cm ON true
            ), qualified AS (
                SELECT v.*,
                    CASE WHEN qualified_at >= @fresh
                            AND qualification_policy_version = @policy
                            AND (ccu_at >= @fresh OR visits_at >= @fresh)
                        THEN qualification_status ELSE 'undetermined' END AS effective_qualification
                FROM visible v
            ), filtered AS (
                SELECT q.*,
                    CASE WHEN @sort = 'first_seen' THEN first_seen
                        WHEN @sort = 'last_discovered' THEN last_seen
                        WHEN @sort = 'last_measured' THEN measured_at END AS sort_time,
                    CASE WHEN @sort = 'latest_ccu' THEN ccu_value END AS sort_numeric
                FROM qualified q
                WHERE (@search = '' OR COALESCE(game_name, '') ILIKE
                        '%' || REPLACE(REPLACE(REPLACE(@search, '\', '\\'), '%', '\%'), '_', '\_') || '%'
                        ESCAPE '\')
                    AND (@mode = 'all' OR COALESCE(mode,'unknown') = @mode)
                    AND (@qualification = 'all' OR effective_qualification = @qualification)
                    AND (@measurement = 'all'
                        OR (@measurement = 'measured' AND measured_at IS NOT NULL)
                        OR (@measurement = 'unmeasured' AND measured_at IS NULL))
            )
            SELECT universe_id, root_place_id, game_name, sources, origins, first_seen,
                last_seen, measured_at, mode, mode_reason, next_due_at_utc,
                effective_qualification, qualification_policy_version, qualified_at,
                sort_time, sort_numeric
            FROM filtered
            WHERE @cursor_id = 0 OR
                (@sort = 'universe_id' AND universe_id > @cursor_id) OR
                (@sort IN ('first_seen','last_discovered','last_measured') AND
                    ((@cursor_time::timestamptz IS NOT NULL AND
                        (sort_time < @cursor_time OR sort_time IS NULL
                            OR (sort_time = @cursor_time AND universe_id > @cursor_id)))
                    OR (@cursor_time::timestamptz IS NULL AND sort_time IS NULL AND universe_id > @cursor_id))) OR
                (@sort = 'latest_ccu' AND
                    ((@cursor_numeric::numeric IS NOT NULL AND
                        (sort_numeric < @cursor_numeric OR sort_numeric IS NULL
                            OR (sort_numeric = @cursor_numeric AND universe_id > @cursor_id)))
                    OR (@cursor_numeric::numeric IS NULL AND sort_numeric IS NULL AND universe_id > @cursor_id)))
            ORDER BY CASE WHEN @sort IN ('first_seen','last_discovered','last_measured')
                    THEN sort_time END DESC NULLS LAST,
                CASE WHEN @sort = 'latest_ccu' THEN sort_numeric END DESC NULLS LAST,
                universe_id ASC
            LIMIT @limit
            """;
        var rows = new List<DbGame>(query.Limit + 1);
        await using (var command = await PostgresCommands.CreateAsync(db, sql, cancellationToken,
            ("floor", evidenceFloor), ("as_of", asOfUtc), ("fresh", freshAfter),
            ("source", query.Source), ("search", query.Search ?? ""),
            ("mode", query.Mode), ("qualification", query.Qualification),
            ("measurement", query.Measurement), ("sort", query.SortBy),
            ("policy", GameQualificationPolicy.Version),
            ("cursor_id", cursor?.UniverseId ?? 0L),
            ("cursor_time", cursor?.SortTime), ("cursor_numeric", cursor?.SortNumeric),
            ("limit", query.Limit + 1)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(new DbGame(reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetInt64(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetFieldValue<string[]>(3), reader.GetInt64(4), reader.GetDateTime(5),
                    reader.GetDateTime(6), reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetDateTime(10),
                    reader.GetString(11), reader.IsDBNull(12) ? null : reader.GetString(12),
                    reader.IsDBNull(13) ? null : reader.GetDateTime(13),
                    reader.IsDBNull(14) ? null : reader.GetDateTime(14),
                    reader.IsDBNull(15) ? null : reader.GetDecimal(15)));
        }

        bool hasMore = rows.Count > query.Limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var growth = await ReadGrowthAsync(rows.Select(row => row.UniverseId).ToArray(),
            asOfUtc, evidenceFloor, cancellationToken);
        var items = new List<MonitoredGameItem>(rows.Count);
        foreach (DbGame row in rows)
        {
            GrowthRecord[] points = growth.TryGetValue(row.UniverseId, out var all) ? all : Array.Empty<GrowthRecord>();
            MetricGrowth ccu = GameGrowthCalculator.Calculate("ccu", Filter(points, "ccu"), asOfUtc);
            MetricGrowth visits = GameGrowthCalculator.Calculate("visits", Filter(points, "visits"), asOfUtc);
            items.Add(new MonitoredGameItem(row.UniverseId, row.RootPlaceId, row.Name,
                row.Sources, row.Origins, row.FirstSeen, row.LastSeen, row.MeasuredAt,
                row.MeasuredAt is null ? "no_retained_measurement" : "retained_measurement",
                row.Mode ?? "unknown", row.ModeReason ?? "no_retained_monitoring_snapshot",
                row.Due, row.Qualification,
                row.Qualification == "undetermined" ? "stale_missing_or_unversioned_qualification"
                    : "fresh_retained_qualification", row.QualificationPolicyVersion ?? "unknown",
                ToMetric(ccu), ToMetric(visits)));
        }
        DbGame? last = hasMore ? rows[^1] : null;
        string? next = last is null ? null : EncodeCursor(new CursorState(1, signature, asOfUtc,
            last.UniverseId, last.SortTime, last.SortNumeric));
        return new(asOfUtc, evidenceFloor, Scope,
            "pinned_immutable_evidence;metadata_mutable;monitoring_eligibility_current;not_a_database_snapshot",
            GameGrowthPolicy.Version, query with { Cursor = null }, items, hasMore, next,
            ["first_seen_is_retained_only", "unmeasured_means_no_retained_compatible_measurement",
                "game_metadata_not_historically_versioned", "monitoring_eligibility_is_current_state",
                "next_due_only_when_candidate_snapshot_exists",
                "qualification_is_current_retained_snapshot_not_a_prediction"]);
    }

    private async Task<Dictionary<long, GrowthRecord[]>> ReadGrowthAsync(long[] ids, DateTime asOfUtc,
        DateTime floor, CancellationToken cancellationToken)
    {
        var result = new Dictionary<long, List<GrowthRecord>>();
        if (ids.Length == 0) return new();
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT universe_id, metric_key, observed_at_utc, value
            FROM game_observations
            WHERE universe_id = ANY(@ids) AND source_id = 'roblox' AND entity_kind = 'game'
                AND ((metric_key = 'ccu' AND unit_scale = 'concurrent_players')
                    OR (metric_key = 'visits' AND unit_scale = 'count'))
                AND data_quality = 'observed' AND region IS NULL AND language IS NULL
                AND window_start_utc = observed_at_utc AND window_end_utc = observed_at_utc
                AND value >= 0 AND value = TRUNC(value)
                AND observed_at_utc BETWEEN @since AND @as_of
                AND persisted_at_utc <= @as_of AND expires_at_utc > @floor
            ORDER BY universe_id, metric_key, observed_at_utc, id
            """, cancellationToken, ("ids", ids), ("since", asOfUtc - HistoryHorizon),
            ("as_of", asOfUtc), ("floor", floor));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            long id = reader.GetInt64(0);
            if (!result.TryGetValue(id, out var entries)) result[id] = entries = [];
            entries.Add(new GrowthRecord(reader.GetString(1), reader.GetDateTime(2), reader.GetDecimal(3)));
        }
        return result.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }

    private static IReadOnlyList<GrowthPoint> Filter(IEnumerable<GrowthRecord> all, string metric) =>
        all.Where(record => record.Metric == metric)
            .Select(record => new GrowthPoint(record.AtUtc, record.Value)).ToArray();

    private static MonitoredGameMetric ToMetric(MetricGrowth metric)
    {
        string availability = metric.LatestUnavailableReason ?? "retained_value";
        string freshness = metric.LatestAtUtc is null ? "unknown"
            : metric.LatestUnavailableReason is null ? "fresh" : "stale_or_inconsistent";
        return new(metric.Metric, metric.Unit, metric.LatestValue, metric.LatestAtUtc,
            availability, freshness, metric.Windows.Single(w => w.Days == 1),
            metric.Windows.Single(w => w.Days == 3), metric.Windows.Single(w => w.Days == 7));
    }

    private static void Validate(MonitoredGamesQuery query)
    {
        if (query.Source is not ("all" or "roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer" or "roblox_universe_scan")
            || query.Mode is not ("all" or "active" or "reserve" or "probe" or "charts" or "unknown")
            || query.Qualification is not ("all" or "rising" or "stable_low" or "observed_not_rising" or "undetermined")
            || query.Measurement is not ("all" or "measured" or "unmeasured")
            || query.SortBy is not ("first_seen" or "last_discovered" or "last_measured" or "latest_ccu" or "universe_id")
            || query.Limit is < 1 or > 100
            || query.Search?.Length > MaximumSearchLength || query.Cursor?.Length > 1024)
            throw new ArgumentException("Invalid bounded monitored-games query.");
    }

    private static string QuerySignature(MonitoredGamesQuery query)
    {
        string canonical = JsonSerializer.Serialize(new { query.Source, query.Search, query.Mode,
            query.Qualification, query.Measurement, query.SortBy, query.Limit });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private static string EncodeCursor(CursorState state) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(state)));

    private static CursorState? DecodeCursor(string? encoded)
    {
        if (encoded is null) return null;
        try
        {
            if (encoded.Length > 1024) throw new ArgumentException("Cursor too long.");
            var state = JsonSerializer.Deserialize<CursorState>(Convert.FromBase64String(encoded));
            return state ?? throw new ArgumentException("Empty cursor.");
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw new ArgumentException("Invalid cursor.", exception);
        }
    }

    private sealed record CursorState(int Version, string Signature, DateTime AsOfUtc,
        long UniverseId, DateTime? SortTime, decimal? SortNumeric);

    private sealed record DbGame(long UniverseId, long? RootPlaceId, string? Name,
        string[] Sources, long Origins, DateTime FirstSeen, DateTime LastSeen,
        DateTime? MeasuredAt, string? Mode, string? ModeReason, DateTime? Due,
        string Qualification, string? QualificationPolicyVersion, DateTime? QualifiedAt,
        DateTime? SortTime, decimal? SortNumeric);

    private sealed record GrowthRecord(string Metric, DateTime AtUtc, decimal Value);
}
