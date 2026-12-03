using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class AnalyticsDiagnosticsTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public void MedianUsesBothMiddleIntervalsAndMissingWindowIsAGap()
    {
        DateTime end = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);
        DiagnosticObservation Point(DateTime at) => new(Guid.NewGuid(), 1, at, "ccu", 0,
            "concurrent_players", "observed", at, "fixture");
        var metric = PostgresAnalyticsDiagnostics.Summarize(1, "ccu", [Point(end.AddSeconds(-40)),
            Point(end.AddSeconds(-30)), Point(end)], end.AddSeconds(-40), end, TimeSpan.FromSeconds(5));
        Assert.Equal(20m, metric.MedianIntervalSeconds);
        Assert.Equal(2, metric.Gaps);
        var missing = PostgresAnalyticsDiagnostics.Summarize(1, "visits", [], end.AddHours(-1), end, TimeSpan.FromMinutes(5));
        Assert.Equal(1, missing.Gaps);
        Assert.Equal(0, missing.Coverage);
    }

    [Fact]
    public async Task BoundedExportRetainsZeroAndSeparatesCatalogReasonsWithoutWrites()
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        await using var db = fixture.CreateContext();
        for (long id = 1; id <= 5; id++)
        {
            foreach (DateTime at in new[] { now.AddMinutes(-15), now.AddMinutes(-5), now })
                db.GameObservations.Add(new GameObservationRow
                {
                    Id = Guid.NewGuid(), UniverseId = id, SourceId = "roblox", EntityKind = "game", ExternalEntityId = id.ToString(),
                    SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
                    MetricKey = "ccu", Value = 0, UnitScale = "concurrent_players", WindowStartUtc = at, WindowEndUtc = at,
                    ObservedAtUtc = at, CollectedAtUtc = at, DataQuality = "observed", Provenance = "fixture", AdapterVersion = "test",
                    PersistedAtUtc = now.AddMinutes(-1), ExpiresAtUtc = now.AddDays(1)
                });
        }
        await db.SaveChangesAsync();
        for (long id = 2; id <= 5; id++)
        {
            DateTime persisted = id == 2 ? now.AddHours(-9) : now;
            string version = id == 3 ? "old-policy" : GameQualificationPolicy.Version;
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO candidate_monitor_snapshots
                (id,universe_id,mode,reason,qualification_status,qualification_policy_version,mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
                VALUES ({Guid.NewGuid()},{id},'active','insufficient_comparable_history','undetermined',{version},{persisted},{persisted},{now.AddHours(1)},{now.AddDays(1)})
                """);
        }
        await db.Database.ExecuteSqlRawAsync("UPDATE game_observations SET expires_at_utc = persisted_at_utc + interval '1 second' WHERE universe_id=4");
        int jobsBefore = await db.Jobs.CountAsync();
        int rowsBefore = await db.GameObservations.CountAsync();
        var report = await new PostgresAnalyticsDiagnostics(db).ReadAsync([1, 2, 3, 4, 5], now.AddHours(-1), now, TimeSpan.FromMinutes(5), default);
        Assert.Equal(12, report.Observations.Count);
        Assert.All(report.Observations, row => Assert.Equal(0, row.Value));
        Assert.Equal(new[] { "missing_retained_snapshot", "stale_snapshot", "version_mismatch", "no_fresh_observation", "stored_undetermined" },
            report.Qualifications.Select(row => row.DiagnosticReason));
        Assert.Equal(0, report.Metrics.Single(row => row.UniverseId == 4 && row.MetricKey == "ccu").Count);
        Assert.All(report.Metrics.Where(row => row.MetricKey == "visits"), row => Assert.Null(row.AgeSeconds));
        Assert.Equal(rowsBefore, await db.GameObservations.CountAsync());
        Assert.Equal(jobsBefore, await db.Jobs.CountAsync());
        Assert.Equal("jobs_in_requested_period_and_selected_game_metadata; table_stats_are_estimates",
            report.OperationalSummary.GetProperty("scope").GetString());
        Assert.NotEmpty(report.OperationalSummary.GetProperty("historyIndexes").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, report.ObservationReadPlan.ValueKind);
        var fixturePoints = report.Observations.Where(row => row.UniverseId == 1 && row.MetricKey == "ccu")
            .Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray();
        var profile = new TemporalCadenceProfile("fixture", TimeSpan.FromMinutes(15), 1m, 4, 1m);
        var persistedResult = TemporalCcuCalculator.Calculate(fixturePoints, now.AddMinutes(-15), now, now, profile);
        var directResult = TemporalCcuCalculator.Calculate([
            new(now.AddMinutes(-15), 0), new(now.AddMinutes(-5), 0), new(now, 0)],
            now.AddMinutes(-15), now, now, profile);
        Assert.Equal(directResult.MeanForTrend, persistedResult.MeanForTrend);
        Assert.Equal(directResult.CoveredSeconds, persistedResult.CoveredSeconds);
        Assert.Equal("complete", persistedResult.Status);
    }

    [Fact]
    public async Task ComparableExportExcludesForeignUnitsScopesFutureAndLatePersistence()
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        await using var db = fixture.CreateContext();
        for (int i = 0; i < 7; i++)
        {
            DateTime at = i == 5 ? now.AddMinutes(1) : now.AddMinutes(-5);
            db.GameObservations.Add(new GameObservationRow
            {
                Id = Guid.NewGuid(), UniverseId = 1, SourceId = i == 1 ? "other" : "roblox", EntityKind = "game", ExternalEntityId = "1",
                SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
                MetricKey = "ccu", Value = 20, UnitScale = i == 2 ? "wrong" : "concurrent_players",
                WindowStartUtc = i == 3 ? at.AddMinutes(-1) : at, WindowEndUtc = at,
                ObservedAtUtc = at, CollectedAtUtc = at, Region = i == 4 ? "US" : null,
                DataQuality = "observed", Provenance = "fixture", AdapterVersion = "test",
                PersistedAtUtc = i == 6 ? now.AddSeconds(1) : now.AddMinutes(-1), ExpiresAtUtc = now.AddDays(1)
            });
        }
        await db.SaveChangesAsync();
        var report = await new PostgresAnalyticsDiagnostics(db).ReadAsync([1], now.AddHours(-1), now, TimeSpan.FromMinutes(5), default);
        Assert.Single(report.Observations);
    }

    [Fact]
    public async Task RejectsUnboundedPeriodBeforeQuery()
    {
        await using var db = fixture.CreateContext();
        await Assert.ThrowsAsync<ArgumentException>(() => new PostgresAnalyticsDiagnostics(db)
            .ReadAsync([1], DateTime.UtcNow.AddDays(-15), DateTime.UtcNow, TimeSpan.FromMinutes(5), default));
    }

    [Fact]
    public async Task ActualPostgresHistoryMatchesNonuniformWeightedFixtureAndHonorsCancellation()
    {
        DateTime now = DateTime.UtcNow.AddSeconds(-1);
        // PostgreSQL timestamps retain microseconds; align fixture bounds before computing exact parity.
        now = new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc);
        await using var db = fixture.CreateContext();
        foreach (var (at, value) in new[] { (now.AddHours(-24), 2000m), (now.AddHours(-6), 10000m) })
        {
            db.GameObservations.Add(new GameObservationRow
            {
                Id = Guid.NewGuid(), UniverseId = 1, SourceId = "roblox", EntityKind = "game", ExternalEntityId = "1",
                SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"), MetricKey = "ccu", Value = value,
                UnitScale = "concurrent_players", WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at,
                CollectedAtUtc = at, DataQuality = "observed", Provenance = "fixture", AdapterVersion = "test",
                PersistedAtUtc = now.AddMinutes(-1), ExpiresAtUtc = now.AddDays(1)
            });
        }
        await db.SaveChangesAsync();
        var report = await new PostgresAnalyticsDiagnostics(db).ReadAsync([1], now.AddDays(-1), now, TimeSpan.FromHours(6), default);
        var result = TemporalCcuCalculator.Calculate(report.Observations.Select(row => new GrowthPoint(row.ObservedAtUtc, row.Value)).ToArray(),
            now.AddDays(-1), now, now, new("fixture-coarse", TimeSpan.FromDays(1), 1m, 4, 1m));
        Assert.Equal(4000m, result.MeanForTrend);
        Assert.Equal(1m, result.Coverage);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgresAnalyticsDiagnostics(db)
            .ReadAsync([1], now.AddDays(-1), now, TimeSpan.FromHours(6), cancel.Token));
    }

    [Fact]
    public async Task CapacityFailsClosedRatherThanTruncatingExport()
    {
        await using var db = fixture.CreateContext();
        // Only this owned disposable fixture bypasses per-row telemetry side effects during bulk seeding.
        // Trigger state is restored transactionally even if setup fails; the diagnostic reader never disables triggers.
        await using (var seed = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE game_observations DISABLE TRIGGER monitoring_observation_events");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT INTO game_observations
                (id,universe_id,semantic_key,payload_hash,source_id,external_entity_id,entity_kind,metric_key,value,unit_scale,
                    window_start_utc,window_end_utc,observed_at_utc,collected_at_utc,data_quality,provenance,adapter_version,persisted_at_utc,expires_at_utc)
                SELECT gen_random_uuid(),1,md5(i::text),md5(i::text),'roblox','1','game','ccu',10,'concurrent_players',
                    at,at,at,at,'observed','fixture','test',statement_timestamp()-interval '1 minute',statement_timestamp()+interval '1 day'
                FROM generate_series(1,50001) i
                CROSS JOIN LATERAL (SELECT statement_timestamp()-i*interval '1 second' AS at) sample
                """);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE game_observations ENABLE TRIGGER monitoring_observation_events");
            await seed.CommitAsync();
        }
        DateTime now = DateTime.UtcNow;
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => new PostgresAnalyticsDiagnostics(db)
            .ReadAsync([1], now.AddDays(-1), now, TimeSpan.FromMinutes(5), default));
        Assert.Contains("capacity exceeded", exception.Message);
        Assert.Equal(50001, await db.GameObservations.CountAsync());
        Assert.Empty(await db.Jobs.ToArrayAsync());
    }
}
