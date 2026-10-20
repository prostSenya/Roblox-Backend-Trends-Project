using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// SQL filters and sorts BEFORE LIMIT/OFFSET. Qualification comes from fresh, persisted
/// decisions only; an unmeasured game is never represented as not-rising.
/// </summary>
public sealed class PostgresDiscoveryCatalogBrowser(TrendsDbContext db, TimeProvider clock)
    : IDiscoveryCatalogBrowser
{
    public async Task<DiscoveryBrowsePage> BrowseAsync(DiscoveryBrowseFilter filter, CancellationToken cancellationToken)
    {
        Validate(filter);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime freshAfter = now.AddHours(-GameGrowthPolicy.MaximumLatestAgeHours);
        var result = new List<DiscoveryBrowseItem>();
        long total = 0;
        await using var command = await PostgresCommands.CreateAsync(db, """
            WITH live AS (
                SELECT o.universe_id, MIN(o.fetched_at_utc) AS first_seen,
                    MAX(o.fetched_at_utc) AS last_seen, COUNT(*) AS origin_count,
                    MAX(NULLIF(o.evidence_json->>'Genre', '')) AS discovery_genre,
                    MAX(NULLIF(o.evidence_json->>'Name', '')) AS discovery_name
                FROM discovery_origins o
                WHERE o.expires_at_utc > statement_timestamp()
                    AND o.persisted_at_utc <= statement_timestamp()
                    AND (@source = 'all' OR o.source_id = @source)
                GROUP BY o.universe_id
            ), candidates AS (
                SELECT live.*, COALESCE(g.name, live.discovery_name) AS game_name,
                    ccu.value AS latest_ccu, ccu.observed_at_utc AS ccu_observed,
                    CASE WHEN prior_ccu.value > 0 AND ccu.value IS NOT NULL
                        THEN (ccu.value - prior_ccu.value) * 100 / prior_ccu.value
                        ELSE NULL END AS ccu_growth_percent,
                    CASE WHEN prior_visits.value IS NOT NULL AND visits.value >= prior_visits.value
                            AND visits.observed_at_utc > prior_visits.observed_at_utc
                        THEN (visits.value - prior_visits.value) * 86400
                            / EXTRACT(EPOCH FROM (visits.observed_at_utc - prior_visits.observed_at_utc))
                        ELSE NULL END AS visits_per_day,
                    monitoring.mode AS monitoring_mode,
                    CASE WHEN monitoring.persisted_at_utc >= @fresh_after
                            AND monitoring.qualification_policy_version = @version
                            AND EXISTS (
                                SELECT 1 FROM game_observations freshness
                                WHERE freshness.universe_id = live.universe_id
                                    AND freshness.source_id = 'roblox'
                                    AND freshness.entity_kind = 'game'
                                    AND freshness.metric_key IN ('ccu','visits')
                                    AND freshness.data_quality = 'observed'
                                    AND freshness.expires_at_utc > statement_timestamp()
                                    AND freshness.observed_at_utc BETWEEN @fresh_after AND @now
                            ) THEN monitoring.qualification_status
                        ELSE 'undetermined' END AS qualification
                FROM live
                LEFT JOIN games g ON g.universe_id = live.universe_id AND g.expires_at_utc > statement_timestamp()
                LEFT JOIN LATERAL (
                    SELECT value, observed_at_utc FROM game_observations obs
                    WHERE obs.universe_id = live.universe_id AND obs.source_id = 'roblox'
                        AND obs.entity_kind = 'game' AND obs.metric_key = 'ccu'
                        AND obs.unit_scale = 'concurrent_players' AND obs.data_quality = 'observed'
                        AND obs.region IS NULL AND obs.language IS NULL
                        AND obs.window_start_utc = obs.observed_at_utc AND obs.window_end_utc = obs.observed_at_utc
                        AND obs.value >= 0 AND obs.expires_at_utc > statement_timestamp()
                        AND obs.observed_at_utc BETWEEN @fresh_after AND @now
                    ORDER BY obs.observed_at_utc DESC, obs.id DESC LIMIT 1
                ) ccu ON true
                LEFT JOIN LATERAL (
                    SELECT value FROM game_observations obs
                    WHERE obs.universe_id = live.universe_id AND obs.source_id = 'roblox'
                        AND obs.entity_kind = 'game' AND obs.metric_key = 'ccu'
                        AND obs.unit_scale = 'concurrent_players' AND obs.data_quality = 'observed'
                        AND obs.region IS NULL AND obs.language IS NULL
                        AND obs.window_start_utc = obs.observed_at_utc AND obs.window_end_utc = obs.observed_at_utc
                        AND obs.value >= 0 AND obs.expires_at_utc > statement_timestamp()
                        AND ccu.observed_at_utc IS NOT NULL
                        AND obs.observed_at_utc BETWEEN ccu.observed_at_utc - INTERVAL '27 hours'
                            AND ccu.observed_at_utc - INTERVAL '21 hours'
                    ORDER BY ABS(EXTRACT(EPOCH FROM (obs.observed_at_utc - (ccu.observed_at_utc - INTERVAL '24 hours')))),
                        obs.observed_at_utc, obs.id LIMIT 1
                ) prior_ccu ON true
                LEFT JOIN LATERAL (
                    SELECT value, observed_at_utc FROM game_observations obs
                    WHERE obs.universe_id = live.universe_id AND obs.source_id = 'roblox'
                        AND obs.entity_kind = 'game' AND obs.metric_key = 'visits'
                        AND obs.unit_scale = 'count' AND obs.data_quality = 'observed'
                        AND obs.region IS NULL AND obs.language IS NULL
                        AND obs.window_start_utc = obs.observed_at_utc AND obs.window_end_utc = obs.observed_at_utc
                        AND obs.value >= 0 AND obs.expires_at_utc > statement_timestamp()
                        AND obs.observed_at_utc BETWEEN @fresh_after AND @now
                    ORDER BY obs.observed_at_utc DESC, obs.id DESC LIMIT 1
                ) visits ON true
                LEFT JOIN LATERAL (
                    SELECT value, observed_at_utc FROM game_observations obs
                    WHERE obs.universe_id = live.universe_id AND obs.source_id = 'roblox'
                        AND obs.entity_kind = 'game' AND obs.metric_key = 'visits'
                        AND obs.unit_scale = 'count' AND obs.data_quality = 'observed'
                        AND obs.region IS NULL AND obs.language IS NULL
                        AND obs.window_start_utc = obs.observed_at_utc AND obs.window_end_utc = obs.observed_at_utc
                        AND obs.value >= 0 AND obs.expires_at_utc > statement_timestamp()
                        AND visits.observed_at_utc IS NOT NULL
                        AND obs.observed_at_utc BETWEEN visits.observed_at_utc - INTERVAL '27 hours'
                            AND visits.observed_at_utc - INTERVAL '21 hours'
                    ORDER BY ABS(EXTRACT(EPOCH FROM (obs.observed_at_utc - (visits.observed_at_utc - INTERVAL '24 hours')))),
                        obs.observed_at_utc, obs.id LIMIT 1
                ) prior_visits ON true
                LEFT JOIN LATERAL (
                    SELECT mode, qualification_status, qualification_policy_version, persisted_at_utc
                    FROM candidate_monitor_snapshots cm
                    WHERE cm.universe_id = live.universe_id AND cm.expires_at_utc > statement_timestamp()
                    ORDER BY cm.persisted_at_utc DESC, cm.id DESC LIMIT 1
                ) monitoring ON true
            ), filtered AS (
                SELECT * FROM candidates
                WHERE (@minimum::numeric IS NULL OR latest_ccu >= @minimum::numeric)
                  AND (@qualification = 'all' OR qualification = @qualification
                       OR (@qualification = 'not_rising' AND qualification IN ('stable_low','observed_not_rising')))
                  AND (@search = '' OR COALESCE(game_name, '') ILIKE '%' || @search || '%')
                  AND (@genre = '' OR COALESCE(discovery_genre, '') ILIKE '%' || @genre || '%')
                  AND (@mode = 'all' OR COALESCE(monitoring_mode,'unknown') = @mode)
            ), ranked AS (
                SELECT *, ROW_NUMBER() OVER (ORDER BY
                    CASE WHEN @sort = 'ccu_growth' THEN ccu_growth_percent END DESC NULLS LAST,
                    CASE WHEN @sort = 'latest_ccu' THEN latest_ccu END DESC NULLS LAST,
                    CASE WHEN @sort = 'visits_rate' THEN visits_per_day END DESC NULLS LAST,
                    CASE WHEN @sort = 'first_seen' THEN first_seen END DESC NULLS LAST,
                    CASE WHEN @sort = 'last_seen' THEN last_seen END DESC NULLS LAST,
                    CASE WHEN @sort = 'universe_id' THEN universe_id END ASC,
                    universe_id ASC) AS row_num
                FROM filtered
            )
            SELECT page.universe_id, page.game_name, page.discovery_genre,
                page.first_seen, page.last_seen, page.origin_count,
                page.latest_ccu, page.ccu_observed, page.ccu_growth_percent,
                page.visits_per_day, page.qualification, page.monitoring_mode,
                totals.total_rows
            FROM (SELECT COUNT(*)::bigint AS total_rows FROM filtered) totals
            LEFT JOIN (
                SELECT * FROM ranked ORDER BY row_num LIMIT @limit OFFSET @offset
            ) page ON TRUE
            ORDER BY page.row_num
            """, cancellationToken,
            ("source", filter.Source), ("minimum", filter.MinCcu),
            ("qualification", filter.Qualification), ("sort", filter.SortBy),
            ("search", filter.Search ?? ""), ("genre", filter.Genre ?? ""),
            ("mode", filter.Mode ?? "all"), ("fresh_after", freshAfter),
            ("now", now), ("version", GameQualificationPolicy.Version),
            ("limit", filter.PageSize), ("offset", (filter.Page - 1) * filter.PageSize));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            total = reader.GetInt64(12);
            if (reader.IsDBNull(0)) continue; // empty or out-of-range page; count remains accurate
            result.Add(new DiscoveryBrowseItem(reader.GetInt64(0),
                reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.GetDateTime(3), reader.GetDateTime(4), reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetDecimal(6),
                reader.IsDBNull(7) ? null : reader.GetDateTime(7),
                reader.IsDBNull(8) ? null : reader.GetDecimal(8),
                reader.IsDBNull(9) ? null : reader.GetDecimal(9),
                reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetString(11)));
        }
        return new DiscoveryBrowsePage(filter, total, "retained_sources_fresh_monitoring_only",
            "ccu_growth=24h_latest-to-nearest-baseline_pct; null_without_comparable_24h_sample",
            result);
    }

    public static void Validate(DiscoveryBrowseFilter value)
    {
        if (value.Source is not ("all" or "roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer")
            || value.Qualification is not ("all" or "rising" or "not_rising" or "undetermined")
            || value.SortBy is not ("last_seen" or "first_seen" or "universe_id" or "latest_ccu" or "ccu_growth" or "visits_rate")
            || value.Page is < 1 or > 10000 || value.PageSize is < 1 or > 100
            || value.MinCcu is < 0 or > 100000000m
            || value.Search?.Length > 80 || value.Genre?.Length > 80
            || value.Mode is not (null or "all" or "active" or "reserve" or "probe" or "charts" or "unknown"))
            throw new ArgumentException("Invalid bounded discovery browse filter.", nameof(value));
    }
}
