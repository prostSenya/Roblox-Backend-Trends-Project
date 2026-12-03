using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogStatisticsTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task CatalogIsBatchedAndRestartCannotOverlapInflightWork()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await SeedAsync(db, 123, now);
        var queue = new PostgresJobQueue(db);
        var first = await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(DateTime.UtcNow))
            .RunOnceAsync(false, true, default);
        Assert.Equal(123, first.ConsideredGames);
        Assert.Equal(3, first.ScheduledBatches);
        var jobs = await db.Jobs.AsNoTracking().ToArrayAsync();
        long[] all = jobs.SelectMany(job => Payload(job.PayloadJson)).ToArray();
        Assert.Equal(123, all.Distinct().Count());
        Assert.All(jobs, job => Assert.InRange(Payload(job.PayloadJson).Length, 1, 50));
        var restarted = new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now.AddMinutes(10)));
        Assert.Equal(0, (await restarted.RunOnceAsync(false, true, default)).ScheduledBatches);
        Assert.Equal(3, await db.Jobs.CountAsync());
    }

    [Fact]
    public async Task PartialResponsePersistsOnlyObservedFactsWithoutMetadataAndFencesLostLease()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await SeedAsync(db, 2, now);
        var queue = new PostgresJobQueue(db);
        await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(DateTime.UtcNow)).RunOnceAsync(false, true, default);
        var lease = (await queue.ClaimAsync([CatalogStatisticsJobPayload.JobType], "roblox", "test", TimeSpan.FromMinutes(2), default))!;
        var adapter = new Adapter(new(SourceAvailability.Available, [Observation(1, now)], null, null));
        var handler = new CatalogStatisticsJobHandler([adapter], new PostgresObservationStore(db), new FixedClock(DateTime.UtcNow));
        Assert.False(await handler.ExecuteAsync(lease with { LeaseToken = Guid.NewGuid() }, default));
        Assert.Empty(await db.GameObservations.ToArrayAsync());
        Assert.True(await handler.ExecuteAsync(lease, default));
        Assert.Equal(2, adapter.Calls);
        Assert.Empty(await db.Games.ToArrayAsync());
        var row = Assert.Single(await db.GameObservations.ToArrayAsync());
        Assert.Equal(1, row.UniverseId);
        Assert.Equal(45, (row.ExpiresAtUtc - row.PersistedAtUtc).TotalDays);
        var page = await new PostgresDiscoveryCatalogBrowser(db, new FixedClock(DateTime.UtcNow)).BrowseAsync(new(), default);
        Assert.Equal(33, page.Items.Single(item => item.UniverseId == 1).LatestCcu);
        Assert.Null(page.Items.Single(item => item.UniverseId == 2).LatestCcu);
        Assert.Equal(0, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(DateTime.UtcNow))
            .RunOnceAsync(false, true, default)).ScheduledBatches); // Omitted ID waits until the next round.
        Assert.Equal(2, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now.AddMinutes(5)))
            .RunOnceAsync(false, true, default)).ConsideredGames); // Next bucket, rather than an accidental ten-minute cadence.
    }

    [Fact]
    public async Task ReserveKeepsDailyCadenceAndChartsRespectsSeparateControl()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await SeedAsync(db, 3, now);
        await new PostgresObservationStore(db).SaveAsync(null, [Observation(1, now.AddHours(-2))], default);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO candidate_monitor_snapshots
                (id,universe_id,mode,reason,qualification_status,qualification_policy_version,
                 mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
            VALUES ({Guid.NewGuid()},1,'reserve','test','undetermined','test',
                {now},{now},{now.AddHours(24)},{now.AddDays(45)})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO roblox_chart_tracking_snapshots
                (id,universe_id,last_top_seen_at_utc,first_tracked_at_utc,persisted_at_utc,expires_at_utc)
            VALUES ({Guid.NewGuid()},2,{now},{now},{now},{now.AddDays(45)})
            """);
        var service = new PostgresCatalogStatisticsScheduler(db, new PostgresJobQueue(db), new FixedClock(DateTime.UtcNow));
        Assert.Equal(0, (await service.RunOnceAsync(false, false, default)).ScheduledBatches);
        Assert.Equal(1, (await service.RunOnceAsync(false, true, default)).ConsideredGames);
        Assert.Equal(3, Assert.Single(Payload((await db.Jobs.SingleAsync()).PayloadJson)));
        Assert.Equal(1, (await service.RunOnceAsync(true, false, default)).ConsideredGames);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReserveOmissionDoesNotCauseFiveMinuteRetries(bool hasOldObservation)
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        await SeedAsync(db, 1, now);
        if (hasOldObservation)
            await new PostgresObservationStore(db).SaveAsync(null, [Observation(1, now.AddHours(-25))], default);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO candidate_monitor_snapshots
                (id,universe_id,mode,reason,qualification_status,qualification_policy_version,
                 mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
            VALUES ({Guid.NewGuid()},1,'reserve','test','undetermined','test',
                {now},{now},{now.AddHours(24)},{now.AddDays(45)})
            """);
        var queue = new PostgresJobQueue(db);
        now = DateTime.UtcNow;
        Assert.Equal(1, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now))
            .RunOnceAsync(false, true, default)).ScheduledBatches);
        var lease = (await queue.ClaimAsync([CatalogStatisticsJobPayload.JobType], "roblox", "test",
            TimeSpan.FromMinutes(2), default))!;
        Assert.True(await new PostgresObservationStore(db).SaveAndCompleteAsync(
            lease.JobId, lease.LeaseToken, null, [], default));
        Assert.Equal(0, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now.AddMinutes(5)))
            .RunOnceAsync(false, true, default)).ScheduledBatches);
        Assert.Equal(1, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now.AddHours(24).AddMinutes(1)))
            .RunOnceAsync(false, true, default)).ScheduledBatches);
    }

    private static long[] Payload(string json) => JsonSerializer.Deserialize<CatalogStatisticsJobPayload>(json,
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!.UniverseIds;

    private static Task SeedAsync(TrendsDbContext db, int count, DateTime now) =>
        new PostgresDiscoveryCatalog(db).IngestAsync(Enumerable.Range(1, count).Select(id =>
            new DiscoveryOrigin(id, "roblox_search", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"test:{id}"))).ToLowerInvariant(),
                now.AddMinutes(-1), "{\"Name\":\"test\"}")).ToArray(), null, default);

    private static ObservationDto Observation(long id, DateTime now) => new("roblox", id.ToString(), "game", "ccu", 33,
        "concurrent_players", now, now, now, now, null, null, "observed", "test", "test");

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
    }

    private sealed class Adapter(SourceBatch<ObservationDto> result) : ITrendSourceAdapter
    {
        public int Calls { get; private set; }
        public string SourceId => "roblox";
        public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("Statistics must never request metadata.");
        public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken ct)
        {
            Calls++;
            Assert.InRange(request.ExternalEntityIds.Count, 1, 50);
            return Task.FromResult(result);
        }
    }
}
