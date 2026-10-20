using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Read-only, retained and source-comparable Roblox observations; never creates jobs.</summary>
public sealed class PostgresGameGrowthReader(TrendsDbContext db) : IGameGrowthReader
{
    private const int MaximumRankingCandidates = 10000;
    private static readonly TimeSpan HistoryHorizon = TimeSpan.FromDays(15);

    public async Task<GameGrowthReport> GetAsync(long universeId, DateTime asOfUtc, CancellationToken cancellationToken)
    {
        var observations = await ReadAsync([universeId], asOfUtc, cancellationToken);
        MetricGrowth ccu = GameGrowthCalculator.Calculate("ccu", Filter(observations, universeId, "ccu"), asOfUtc);
        MetricGrowth visits = GameGrowthCalculator.Calculate("visits", Filter(observations, universeId, "visits"), asOfUtc);
        GrowthQualification qualification = GameQualificationEvaluator.Evaluate(
            Filter(observations, universeId, "ccu"), Filter(observations, universeId, "visits"), asOfUtc);
        return new GameGrowthReport(universeId, GameGrowthPolicy.Version, asOfUtc, ccu, visits,
            qualification.Status, qualification.Reason, qualification);
    }

    public async Task<GrowthHistoryPage> HistoryAsync(long universeId, string metric, DateTime asOfUtc,
        DateTime? beforeObservedAtUtc, Guid? beforeId, int limit, CancellationToken cancellationToken)
    {
        // Explicit tuple comparison is supported by PostgreSQL for (timestamptz, uuid).
        // It prevents losing simultaneous snapshots across a page boundary.
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT id, observed_at_utc, value, expires_at_utc
            FROM game_observations
            WHERE universe_id = @universe_id AND source_id = 'roblox' AND entity_kind = 'game'
              AND metric_key = @metric AND unit_scale = @unit AND data_quality = 'observed'
              AND region IS NULL AND language IS NULL AND window_start_utc = observed_at_utc
              AND window_end_utc = observed_at_utc AND value >= 0 AND value = TRUNC(value)
              AND observed_at_utc <= @as_of AND persisted_at_utc <= @as_of
              AND expires_at_utc > statement_timestamp()
              AND (@before::timestamptz IS NULL OR (observed_at_utc, id) < (@before::timestamptz, @before_id::uuid))
            ORDER BY observed_at_utc DESC, id DESC
            LIMIT @limit
            """, cancellationToken, ("universe_id", universeId), ("metric", metric),
            ("unit", metric == "ccu" ? "concurrent_players" : "count"),
            ("as_of", asOfUtc), ("before", beforeObservedAtUtc),
            ("before_id", beforeId), ("limit", limit + 1));
        var rows = new List<GrowthHistoryPoint>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(new GrowthHistoryPoint(reader.GetGuid(0), reader.GetDateTime(1),
                    reader.GetDecimal(2), reader.GetDateTime(3)));
        }
        bool hasNext = rows.Count > limit;
        if (hasNext) rows.RemoveAt(limit);
        GrowthHistoryPoint? last = hasNext ? rows[^1] : null;
        return new(universeId, metric, metric == "ccu" ? "concurrent_players" : "count", asOfUtc,
            rows, last?.ObservedAtUtc, last?.Id, GameGrowthPolicy.Version);
    }

    public async Task<GrowthRankingPage> RankAsync(string metric, string sortBy, int days,
        DateTime asOfUtc, int page, int pageSize, CancellationToken cancellationToken)
    {
        DateTime retentionNowUtc = db.RetentionNowUtc;
        var candidates = await db.GameObservations.AsNoTracking()
            .Where(row => row.SourceId == "roblox" && row.EntityKind == "game"
                && row.MetricKey == metric && row.UnitScale == (metric == "ccu" ? "concurrent_players" : "count")
                && row.DataQuality == "observed" && row.Region == null && row.Language == null
                && row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
                && row.ObservedAtUtc <= asOfUtc && row.ObservedAtUtc >= asOfUtc - HistoryHorizon
                && row.Value >= 0 && row.Value == decimal.Truncate(row.Value)
                && row.PersistedAtUtc <= asOfUtc && row.ExpiresAtUtc > retentionNowUtc)
            .Select(row => row.UniverseId).Distinct().OrderBy(id => id)
            .Take(MaximumRankingCandidates + 1).ToArrayAsync(cancellationToken);
        if (candidates.Length > MaximumRankingCandidates)
            return new(metric, sortBy, days, GameGrowthPolicy.Version, asOfUtc,
                "retained_observed_games_only", "capacity_exceeded", candidates.Length, 0,
                candidates.Length, page, pageSize, []);

        var ranks = new List<GrowthRankingItem>();
        foreach (long[] group in candidates.Chunk(200))
        {
            var observations = await ReadAsync(group, asOfUtc, cancellationToken, metric);
            var byId = observations.GroupBy(row => row.UniverseId).ToDictionary(grouping => grouping.Key,
                grouping => (IReadOnlyList<GrowthPoint>)grouping.Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray());
            foreach (long universeId in group)
            {
                var points = byId.TryGetValue(universeId, out var list) ? list : [];
                var growth = GameGrowthCalculator.Calculate(metric, points, asOfUtc);
                GrowthWindow window = growth.Windows.Single(item => item.Days == days);
                if (window.Status != "complete") continue;
                decimal? score = sortBy switch
                {
                    "delta" => window.Change?.Difference,
                    "percent" => window.Change?.Percent,
                    "mean" when metric == "ccu" => window.SampledMean,
                    "visits_per_day" when metric == "visits" => window.VisitsPerDay,
                    "rate_change_percent" when metric == "visits" => window.VisitsRateChangePercent,
                    _ => null
                };
                if (score.HasValue) ranks.Add(new(universeId, score.Value, growth.LatestAtUtc, window));
            }
        }
        var sorted = ranks.OrderByDescending(item => item.Score).ThenBy(item => item.UniverseId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArray();
        return new(metric, sortBy, days, GameGrowthPolicy.Version, asOfUtc,
            "retained_observed_games_only", "complete", candidates.Length, ranks.Count,
            candidates.Length - ranks.Count, page, pageSize, sorted);
    }

    private async Task<MetricRecord[]> ReadAsync(IReadOnlyCollection<long> universeIds, DateTime asOfUtc,
        CancellationToken cancellationToken, string? metric = null)
    {
        if (universeIds.Count == 0) return [];
        DateTime since = asOfUtc - HistoryHorizon;
        DateTime retentionNowUtc = db.RetentionNowUtc;
        return await db.GameObservations.AsNoTracking()
            .Where(row => universeIds.Contains(row.UniverseId) && row.SourceId == "roblox"
                && row.EntityKind == "game" && (metric == null || row.MetricKey == metric)
                && ((row.MetricKey == "ccu" && row.UnitScale == "concurrent_players")
                    || (row.MetricKey == "visits" && row.UnitScale == "count"))
                && row.Region == null && row.Language == null && row.DataQuality == "observed"
                && row.WindowStartUtc == row.ObservedAtUtc && row.WindowEndUtc == row.ObservedAtUtc
                && row.Value >= 0 && row.Value == decimal.Truncate(row.Value)
                && row.ObservedAtUtc >= since && row.ObservedAtUtc <= asOfUtc
                && row.PersistedAtUtc <= asOfUtc && row.ExpiresAtUtc > retentionNowUtc)
            .OrderBy(row => row.UniverseId).ThenBy(row => row.ObservedAtUtc).ThenBy(row => row.Id)
            .Select(row => new MetricRecord(row.UniverseId, row.MetricKey, row.ObservedAtUtc, row.Value))
            .ToArrayAsync(cancellationToken);
    }

    private static IReadOnlyList<GrowthPoint> Filter(IEnumerable<MetricRecord> records, long universeId, string metric) =>
        records.Where(record => record.UniverseId == universeId && record.Metric == metric)
            .Select(record => new GrowthPoint(record.ObservedAtUtc, record.Value)).ToArray();

    private sealed record MetricRecord(long UniverseId, string Metric, DateTime ObservedAtUtc, decimal Value);
}
