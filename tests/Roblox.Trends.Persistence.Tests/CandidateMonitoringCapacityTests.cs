using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CandidateMonitoringCapacityTests(PostgresFixture fixture)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ConfiguredCapacityBoundsScanAndJobsAndReportsDeferredWork()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await new PostgresDiscoveryCatalog(db).IngestAsync(Enumerable.Range(1, 40)
            .Select(id => Origin(id, "roblox_search", now)).ToArray(), null, default);
        var service = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(now),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()), new(16, 20));

        Assert.Equal(24, (await service.GetStatusAsync(true, default)).DeferredGames);
        var outcome = await service.RunOnceAsync(default);
        Assert.Equal(20, outcome.DueCandidates);
        Assert.Equal(16, outcome.Scheduled);
        Assert.Equal(4, outcome.Deferred);
        Assert.Equal(16, await db.Jobs.CountAsync(job => job.JobType == "collection"));
        var status = await service.GetStatusAsync(true, default);
        Assert.Equal(24, status.DueGames);
        Assert.Equal(8, status.DeferredGames);
    }

    [Fact]
    public async Task BootstrapCounterCountsDistinctLivePersistedIdentitiesOnly()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var counter = new PostgresDiscoveryBootstrapCatalogCounter(db);
        Assert.Equal(0, await counter.CountLiveUniverseIdsAsync(default));
        await new PostgresDiscoveryCatalog(db).IngestAsync([
            Origin(1, "roblox_search", now), Origin(1, "roblox_recommendations", now),
            Origin(2, "roblox_search", now)], null, default);
        string expiredKey = new('a', 64);
        string futureKey = new('b', 64);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO discovery_origins
                (origin_key, universe_id, source_id, evidence_json, fetched_at_utc, persisted_at_utc, expires_at_utc)
            VALUES ({expiredKey}, 3, 'roblox_search', jsonb_build_object(),
                    {now.AddDays(-3)}, {now.AddDays(-2)}, {now.AddDays(-1)}),
                   ({futureKey}, 4, 'roblox_search', jsonb_build_object(),
                    {now}, {now.AddDays(1)}, {now.AddDays(2)})
            """);

        Assert.Equal(2, await counter.CountLiveUniverseIdsAsync(default));
    }

    private static DiscoveryOrigin Origin(long id, string source, DateTime now)
    {
        string key = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{source}:{id}"))).ToLowerInvariant();
        return new(id, source, key, now.AddMinutes(-1), "{}");
    }

    private sealed class FixedClock(DateTime instant) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(instant, TimeSpan.Zero);
    }
}
