using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogBrowseOptimizationTests(PostgresFixture fixture)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task BrowseKeepsJitLocalAndDoesNotOwnTheCallersTransaction()
    {
        await using var db = fixture.CreateContext();
        await db.Database.OpenConnectionAsync();
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET jit = on;");
            var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(TestNow()));
            Assert.Null(db.Database.CurrentTransaction);
            await browser.BrowseAsync(new(SortBy: "universe_id"), default);
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Equal("on", await ReadSettingAsync("SHOW jit;"));

            await using var external = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync("SET LOCAL jit = on;");
            Assert.Equal("off", await ReadSettingAsync("SHOW transaction_read_only;"));
            await browser.BrowseAsync(new(SortBy: "ccu_growth"), default);
            Assert.Same(external, db.Database.CurrentTransaction);
            Assert.Equal("on", await ReadSettingAsync("SHOW jit;"));
            Assert.Equal("off", await ReadSettingAsync("SHOW transaction_read_only;"));
            await external.RollbackAsync();
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("RESET jit;");
            await db.Database.CloseConnectionAsync();
        }

        async Task<string> ReadSettingAsync(string sql)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = sql;
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            return Assert.IsType<string>(await command.ExecuteScalarAsync());
        }
    }

    [Fact]
    public async Task RegionalIntervalEvidenceCanKeepQualificationWithoutBecomingDisplayMetrics()
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, (990001, "Regional interval", "Adventure"));
        await AddMonitoringAsync(db, 990001, now, "active");
        GameObservationRow interval = Observation(990001, "visits", 1234, now, now);
        interval.Region = "US";
        interval.Language = "en";
        interval.WindowStartUtc = now.AddHours(-1);
        db.GameObservations.Add(interval);
        await db.SaveChangesAsync();

        var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(now));
        foreach (string sort in new[] { "universe_id", "ccu_growth", "visits_rate" })
        {
            DiscoveryBrowsePage page = await browser.BrowseAsync(new(Qualification: "rising", SortBy: sort), default);
            Assert.Equal(1, page.Total);
            DiscoveryBrowseItem item = Assert.Single(page.Items);
            Assert.Equal("rising", item.Qualification);
            Assert.Equal("active", item.MonitoringMode);
            Assert.Null(item.LatestCcu);
            Assert.Null(item.CcuGrowthPercent);
            Assert.Null(item.VisitsPerDay);
        }
    }

    [Fact]
    public async Task QualificationRequiresAcceptedFreshEvidenceForTheSameGame()
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, Enumerable.Range(1, 7)
            .Select(index => (990100L + index, $"Evidence {index}", "Adventure")).ToArray());
        foreach (long id in Enumerable.Range(1, 7).Select(index => 990100L + index))
            await AddMonitoringAsync(db, id, now, "active");

        GameObservationRow foreign = Observation(990101, "visits", 100, now, now);
        foreign.SourceId = "youtube";
        GameObservationRow expired = Observation(990102, "visits", 100, now, now.AddDays(-2));
        expired.ExpiresAtUtc = now.AddMinutes(-1);
        GameObservationRow future = Observation(990103, "visits", 100, now.AddHours(1), now);
        GameObservationRow stale = Observation(990104, "visits", 100, now.AddHours(-9), now);
        GameObservationRow otherMetric = Observation(990105, "favorites", 100, now, now);
        GameObservationRow accepted = Observation(990106, "visits", 100, now, now);
        accepted.Region = "US";
        db.GameObservations.AddRange(foreign, expired, future, stale, otherMetric, accepted);
        await db.SaveChangesAsync();

        var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(now));
        DiscoveryBrowsePage all = await browser.BrowseAsync(new(SortBy: "universe_id"), default);
        Assert.Equal(7, all.Total);
        Assert.All(all.Items.Where(item => item.UniverseId != 990106), item => Assert.Equal("undetermined", item.Qualification));
        Assert.Equal("rising", all.Items.Single(item => item.UniverseId == 990106).Qualification);
        DiscoveryBrowsePage rising = await browser.BrowseAsync(new(Qualification: "rising", SortBy: "last_seen"), default);
        Assert.Equal(1, rising.Total);
        Assert.Equal(990106, Assert.Single(rising.Items).UniverseId);
        DiscoveryBrowsePage unknown = await browser.BrowseAsync(new(Qualification: "undetermined", Page: 7, PageSize: 1), default);
        Assert.Equal(6, unknown.Total);
        Assert.Empty(unknown.Items);
    }

    [Fact]
    public async Task CombinedFiltersPreserveTotalsAndMetricsAcrossEmptyAndOutOfRangePages()
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now,
            (990201, "Target first", "Adventure"), (990202, "Target second", "Adventure"),
            (990203, "Target wrong mode", "Adventure"), (990204, "Target wrong genre", "Racing"),
            (990205, "Other name", "Adventure"));
        foreach (long id in Enumerable.Range(1, 5).Select(index => 990200L + index))
        {
            await AddMonitoringAsync(db, id, now, id == 990203 ? "active" : "reserve");
            db.GameObservations.Add(Observation(id, "ccu", id - 990190, now, now));
            db.GameObservations.Add(Observation(id, "ccu", 10, now.AddDays(-1), now));
            db.GameObservations.Add(Observation(id, "visits", 1200, now, now));
            db.GameObservations.Add(Observation(id, "visits", 1000, now.AddDays(-1), now));
        }
        await db.SaveChangesAsync();

        var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(now));
        var filter = new DiscoveryBrowseFilter(SortBy: "universe_id", Page: 2, PageSize: 1,
            Search: "Target", Genre: "Adventure", Mode: "reserve");
        DiscoveryBrowsePage second = await browser.BrowseAsync(filter, default);
        Assert.Equal(2, second.Total);
        DiscoveryBrowseItem item = Assert.Single(second.Items);
        Assert.Equal(990202, item.UniverseId);
        Assert.Equal(12m, item.LatestCcu);
        Assert.Equal(20m, item.CcuGrowthPercent);
        Assert.Equal(200m, item.VisitsPerDay);
        Assert.Equal("reserve", item.MonitoringMode);
        Assert.Equal("rising", item.Qualification);
        DiscoveryBrowsePage beyond = await browser.BrowseAsync(filter with { Page = 3 }, default);
        Assert.Equal(2, beyond.Total);
        Assert.Empty(beyond.Items);
        DiscoveryBrowsePage empty = await browser.BrowseAsync(filter with { Genre = "Missing" }, default);
        Assert.Equal(0, empty.Total);
        Assert.Empty(empty.Items);
    }

    [Fact]
    public async Task LatestAndNearestBaselineKeepTheirTimestampAndUuidTieBreaks()
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, (990301, "Tie breaks", "Adventure"));
        foreach (string metric in new[] { "ccu", "visits" })
        {
            bool ccu = metric == "ccu";
            Add(Guid.Parse(ccu ? "00000000-0000-0000-0000-000000000010" : "00000000-0000-0000-0000-000000000110"), now, ccu ? 80 : 1100);
            Add(Guid.Parse(ccu ? "00000000-0000-0000-0000-000000000020" : "00000000-0000-0000-0000-000000000120"), now, ccu ? 120 : 1200);
            Add(Guid.Parse(ccu ? "00000000-0000-0000-0000-000000000001" : "00000000-0000-0000-0000-000000000101"), now.AddHours(-25), ccu ? 40 : 900);
            Add(Guid.Parse(ccu ? "00000000-0000-0000-0000-000000000002" : "00000000-0000-0000-0000-000000000102"), now.AddHours(-25), ccu ? 60 : 1000);
            Add(Guid.Parse(ccu ? "00000000-0000-0000-0000-000000000003" : "00000000-0000-0000-0000-000000000103"), now.AddHours(-23), ccu ? 90 : 800);

            void Add(Guid observationId, DateTime at, decimal value)
            {
                GameObservationRow observation = Observation(990301, metric, value, at, now);
                observation.Id = observationId;
                db.GameObservations.Add(observation);
            }
        }
        await db.SaveChangesAsync();

        var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(now));
        foreach (string sort in new[] { "universe_id", "latest_ccu", "ccu_growth", "visits_rate" })
        {
            DiscoveryBrowseItem item = Assert.Single((await browser.BrowseAsync(new(SortBy: sort), default)).Items);
            Assert.Equal(120m, item.LatestCcu);
            Assert.Equal(200m, item.CcuGrowthPercent);
            Assert.Equal(288m, item.VisitsPerDay);
        }
    }

    [Theory]
    [InlineData("exact", 24)]
    [InlineData("endpoints", 27)]
    [InlineData("after", 23)]
    [InlineData("outside", 0)]
    public async Task NearestBaselinePreservesExactAndInclusiveWindowBoundaries(string scenario, int selectedHours)
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, (990401, "Baseline window", "Adventure"));
        foreach (string metric in new[] { "ccu", "visits" })
        {
            bool ccu = metric == "ccu";
            Add(now, ccu ? 200 : 1200);
            switch (scenario)
            {
                case "exact":
                    Add(now.AddHours(-25), ccu ? 50 : 900);
                    Add(now.AddHours(-24), ccu ? 100 : 1000);
                    Add(now.AddHours(-23), ccu ? 150 : 1100);
                    break;
                case "endpoints":
                    // Equal distance at the two inclusive endpoints keeps the earlier timestamp.
                    Add(now.AddHours(-27), ccu ? 100 : 1000);
                    Add(now.AddHours(-21), ccu ? 150 : 1100);
                    break;
                case "after":
                    Add(now.AddHours(-27), ccu ? 50 : 900);
                    Add(now.AddHours(-23), ccu ? 100 : 1000);
                    GameObservationRow regional = Observation(990401, metric, 9999, now.AddHours(-24), now);
                    regional.Region = "US";
                    db.GameObservations.Add(regional);
                    break;
                case "outside":
                    Add(now.AddHours(-27).AddTicks(-10), ccu ? 100 : 1000);
                    Add(now.AddHours(-21).AddTicks(10), ccu ? 150 : 1100);
                    break;
            }

            void Add(DateTime at, decimal value) => db.GameObservations.Add(Observation(990401, metric, value, at, now));
        }
        await db.SaveChangesAsync();

        var browser = new PostgresDiscoveryCatalogBrowser(db, new FixedClock(now));
        foreach (string sort in new[] { "universe_id", "ccu_growth", "visits_rate" })
        {
            DiscoveryBrowseItem item = Assert.Single((await browser.BrowseAsync(new(SortBy: sort), default)).Items);
            Assert.Equal(200m, item.LatestCcu);
            if (selectedHours == 0)
            {
                Assert.Null(item.CcuGrowthPercent);
                Assert.Null(item.VisitsPerDay);
            }
            else
            {
                Assert.Equal(100m, item.CcuGrowthPercent);
                decimal expectedVisitsPerDay = 200m * 24 / selectedHours;
                Assert.NotNull(item.VisitsPerDay);
                Assert.InRange(item.VisitsPerDay.Value, expectedVisitsPerDay - 0.000001m, expectedVisitsPerDay + 0.000001m);
            }
        }
    }

    private static DateTime TestNow()
    {
        DateTime now = DateTime.UtcNow.AddMinutes(-1);
        return new DateTime(now.Ticks / 10 * 10, DateTimeKind.Utc);
    }

    private static async Task AddOriginsAsync(TrendsDbContext db, DateTime now,
        params (long Id, string Name, string Genre)[] games)
    {
        var origins = games.Select(game => new DiscoveryOrigin(game.Id, "roblox_search",
            Guid.NewGuid().ToString("N").PadLeft(64, '0'), now,
            JsonSerializer.Serialize(new { game.Name, game.Genre }))).ToArray();
        await new PostgresDiscoveryCatalog(db).IngestAsync(origins, now.AddDays(2), default);
    }

    private static Task AddMonitoringAsync(TrendsDbContext db, long id, DateTime now, string mode) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO candidate_monitor_snapshots
                (id, universe_id, mode, reason, qualification_status, qualification_policy_version,
                mode_since_utc, persisted_at_utc, next_due_at_utc, expires_at_utc)
            VALUES ({Guid.NewGuid()}, {id}, {mode}, 'fixture', 'rising', {GameQualificationPolicy.Version},
                {now}, {now}, {now.AddHours(6)}, {now.AddDays(2)})
            """);

    private static GameObservationRow Observation(long id, string metric, decimal value, DateTime at, DateTime persisted) => new()
    {
        Id = Guid.NewGuid(), UniverseId = id, SourceId = "roblox", EntityKind = "game",
        ExternalEntityId = id.ToString(CultureInfo.InvariantCulture),
        SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
        MetricKey = metric, Value = value, UnitScale = metric == "ccu" ? "concurrent_players" : "count",
        WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at, CollectedAtUtc = at,
        DataQuality = "observed", Provenance = "fixture://catalog-optimization", AdapterVersion = "fixture-v1",
        PersistedAtUtc = persisted, ExpiresAtUtc = persisted.AddDays(2)
    };

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
