using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CandidateMonitoringTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task SearchAndRecommendationOriginsScheduleSingleMeasurementPerUniversePerSlot()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var catalog = new PostgresDiscoveryCatalog(db);
        await catalog.IngestAsync([Origin(101, "roblox_search", now),
            Origin(101, "roblox_recommendations", now)], null, default);
        var first = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        Assert.Equal(1, (await first.RunOnceAsync(default)).Scheduled);
        Assert.Equal(0, (await first.RunOnceAsync(default)).Scheduled);
        Assert.Equal(1, await db.Jobs.CountAsync(job => job.JobType == "collection"));
        var status = await first.GetGameStatusAsync(101, false, default);
        Assert.Equal("active", status.Mode);
        Assert.Equal(2, status.Sources.Count);
        Assert.Equal("undetermined", status.QualificationStatus);
        Assert.True(status.Eligible);
        var next = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now.AddHours(6)),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        Assert.Equal(1, (await next.RunOnceAsync(default)).Scheduled);
        Assert.Equal(2, await db.Jobs.CountAsync(job => job.JobType == "collection"));
    }

    [Fact]
    public async Task WorkLimitDefersUnscheduledGamesWithoutClaimingTheyWereMonitored()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var catalog = new PostgresDiscoveryCatalog(db);
        var origins = Enumerable.Range(0, 12).Select(i => Origin(200 + i, "roblox_search", now)).ToArray();
        await catalog.IngestAsync(origins, null, default);
        var service = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        var first = await service.RunOnceAsync(default);
        Assert.Equal(8, first.Scheduled);
        Assert.Equal(4, first.Deferred);
        Assert.Equal(4, (await service.RunOnceAsync(default)).Scheduled);
        Assert.Equal(12, await db.Jobs.CountAsync(job => job.JobType == "collection"));
    }

    [Fact]
    public async Task OldChartsMembershipDoesNotBlockGenreOnlyCandidate()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await new PostgresDiscoveryCatalog(db).IngestAsync([Origin(300, "roblox_charts", now)], null, default);
        var service = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        Assert.Equal(1, (await service.RunOnceAsync(default)).Scheduled);
        Assert.Equal("active", (await service.GetGameStatusAsync(300, false, default)).Mode);
    }

    [Fact]
    public async Task CurrentChartsTrackedGameRemainsUnderChartsSchedulerControl()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await new PostgresDiscoveryCatalog(db).IngestAsync([Origin(400, "roblox_charts", now)], null, default);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO roblox_chart_tracking_snapshots
                (id, universe_id, last_top_seen_at_utc, last_up_seen_at_utc,
                 first_tracked_at_utc, persisted_at_utc, expires_at_utc)
            VALUES ({Guid.NewGuid()}, 400, {now}, NULL, {now}, {now}, {now.AddDays(45)})
            """);
        var service = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
        var outcome = await service.RunOnceAsync(default);
        Assert.Equal(0, outcome.Scheduled);
        Assert.Equal(1, outcome.ChartsOwned);
        Assert.Empty(await db.Jobs.Where(job => job.JobType == "collection").ToArrayAsync());
        Assert.Equal("charts", (await service.GetGameStatusAsync(400, false, default)).Mode);
    }

    private static DiscoveryOrigin Origin(long id, string source, DateTime now)
    {
        string key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{source}:{id}"))).ToLowerInvariant();
        return new(id, source, key, now.AddMinutes(-1), "{}");
    }

    private sealed class FixedClock(DateTime time) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(time, TimeSpan.Zero);
    }
}
