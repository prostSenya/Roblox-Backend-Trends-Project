using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>
/// Single-game, bounded display contract. Existing Growth calculator owns all math;
/// no new rankings, probabilistic score or fabricated chart points.
/// </summary>
public sealed class PostgresGameGrowthCardReader(TrendsDbContext db,
    IGameGrowthReader growthReader) : IGameGrowthCardReader
{
    public async Task<GameGrowthCard?> ReadAsync(long universeId, DateTime asOfUtc,
        int historyLimit, CancellationToken cancellationToken)
    {
        if (universeId <= 0 || asOfUtc.Kind != DateTimeKind.Utc || historyLimit is < 1 or > 100)
            throw new ArgumentException("Invalid game growth card request.");

        GameGrowthReport growth = await growthReader.GetAsync(universeId, asOfUtc, cancellationToken);
        GrowthHistoryPage ccu = await growthReader.HistoryAsync(universeId, "ccu", asOfUtc,
            null, null, historyLimit, cancellationToken);
        GrowthHistoryPage visits = await growthReader.HistoryAsync(universeId, "visits", asOfUtc,
            null, null, historyLimit, cancellationToken);

        // Metadata is mutable and not part of the historical evidence snapshot.
        // Origin and monitoring evidence are pinned to the requested as-of instant.
        string? name;
        long? rootPlaceId;
        string[] sources;
        long origins;
        string? mode;
        string? modeReason;
        DateTime? recordedAt;
        DateTime? nextDueAt;
        bool knownMetadata;
        await using (var command = await PostgresCommands.CreateAsync(db, """
            SELECT g.name, g.root_place_id,
                (SELECT COUNT(*)::bigint FROM discovery_origins o
                    WHERE o.universe_id = @id AND o.fetched_at_utc <= @as_of
                      AND o.persisted_at_utc <= @as_of AND o.expires_at_utc > statement_timestamp()),
                ARRAY(SELECT DISTINCT o.source_id FROM discovery_origins o
                    WHERE o.universe_id = @id AND o.fetched_at_utc <= @as_of
                      AND o.persisted_at_utc <= @as_of AND o.expires_at_utc > statement_timestamp()
                    ORDER BY o.source_id),
                cm.mode, cm.reason, cm.persisted_at_utc, cm.next_due_at_utc,
                (g.universe_id IS NOT NULL) AS known_metadata
            FROM (SELECT @id::bigint AS universe_id) request
            LEFT JOIN games g ON g.universe_id = request.universe_id
                AND g.expires_at_utc > statement_timestamp()
            LEFT JOIN LATERAL (
                SELECT mode, reason, persisted_at_utc, next_due_at_utc
                FROM candidate_monitor_snapshots
                WHERE universe_id = request.universe_id AND persisted_at_utc <= @as_of
                    AND expires_at_utc > statement_timestamp()
                ORDER BY persisted_at_utc DESC, id DESC LIMIT 1
            ) cm ON true
            """, cancellationToken, ("id", universeId), ("as_of", asOfUtc)))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new InvalidOperationException("Single-game metadata query returned no row.");
            name = reader.IsDBNull(0) ? null : reader.GetString(0);
            rootPlaceId = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            origins = reader.GetInt64(2);
            sources = reader.GetFieldValue<string[]>(3);
            mode = reader.IsDBNull(4) ? null : reader.GetString(4);
            modeReason = reader.IsDBNull(5) ? null : reader.GetString(5);
            recordedAt = reader.IsDBNull(6) ? null : reader.GetDateTime(6);
            nextDueAt = reader.IsDBNull(7) ? null : reader.GetDateTime(7);
            knownMetadata = reader.GetBoolean(8);
        }
        if (!knownMetadata && origins == 0 && mode is null
            && ccu.Items.Count == 0 && visits.Items.Count == 0)
            return null; // No retained evidence, NOT proof this universe never existed.

        var limitations = new List<string>
        {
            "retained_evidence_only_not_full_game_lifetime",
            "metadata_mutable_and_not_historically_versioned",
            "chart_first_page_only_load_older_points_on_demand",
            "growth_and_qualification_use_experimental_policies",
            "history_expires_with_45_day_retention"
        };
        if (ccu.Items.Count == 0) limitations.Add("no_retained_ccu_points");
        if (visits.Items.Count == 0) limitations.Add("no_retained_visits_points");
        if (growth.Ccu.LatestUnavailableReason is not null)
            limitations.Add("ccu_" + growth.Ccu.LatestUnavailableReason);
        if (growth.Visits.LatestUnavailableReason is not null)
            limitations.Add("visits_" + growth.Visits.LatestUnavailableReason);

        return new GameGrowthCard(universeId, asOfUtc, "retained_roblox_game_observations",
            "metadata_mutable;observations_pinned_to_as_of", name, rootPlaceId,
            sources, origins, mode ?? "unknown", modeReason ?? "no_retained_monitoring_snapshot",
            recordedAt, nextDueAt, growth, Chart(ccu), Chart(visits),
            Age(asOfUtc, growth.Ccu.LatestAtUtc), Age(asOfUtc, growth.Visits.LatestAtUtc),
            Freshness(growth.Ccu), Freshness(growth.Visits), limitations);
    }

    private static double? Age(DateTime atUtc, DateTime? latestUtc) =>
        latestUtc is null ? null : Math.Max(0, (atUtc - latestUtc.Value).TotalHours);

    private static string Freshness(MetricGrowth metric) =>
        metric.LatestAtUtc is null ? "no_retained_observation"
            : metric.LatestUnavailableReason is null ? "fresh"
            : metric.LatestUnavailableReason;

    private static GrowthChartSlice Chart(GrowthHistoryPage page)
    {
        var breaks = new List<GrowthChartBreak>();
        // Page items are descending (observedAtUtc, id); simultaneous measurements can conflict.
        for (int i = 1; i < page.Items.Count; i++)
        {
            GrowthHistoryPoint newer = page.Items[i - 1];
            GrowthHistoryPoint older = page.Items[i];
            double hours = (newer.ObservedAtUtc - older.ObservedAtUtc).TotalHours;
            string? reason = null;
            if (hours <= 0 && newer.Value != older.Value)
                reason = "conflicting_observations_same_timestamp";
            else if (hours > GameGrowthPolicy.MaximumSampleGapHours)
                reason = "interval_exceeds_maximum_sample_gap";
            else if (page.Metric == "visits" && newer.Value < older.Value)
                reason = "cumulative_visits_counter_reset";
            if (reason is not null)
                breaks.Add(new GrowthChartBreak(older.ObservedAtUtc, newer.ObservedAtUtc,
                    hours, reason));
        }
        bool hasEarlier = page.NextBeforeObservedAtUtc.HasValue;
        return new GrowthChartSlice(page, breaks, hasEarlier,
            hasEarlier ? "partial_more_pages" : "retained_points_exhausted",
            "/api/v1/roblox/growth/games/{universeId}/history");
    }
}
