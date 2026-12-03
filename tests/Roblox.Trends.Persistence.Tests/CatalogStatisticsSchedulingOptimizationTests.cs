using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogStatisticsSchedulingOptimizationTests(PostgresFixture fixture)
    : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PlannerPolicyIsScopedToSchedulingAndRestoredAfterCommitFailureOrCancellation(
        bool failAfterInsert, bool cancelAfterInsert)
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, 1);
        await db.Database.OpenConnectionAsync();
        try
        {
            await db.Database.ExecuteSqlRawAsync("SET enable_bitmapscan = on; SET jit = on;");
            using var cancellation = new CancellationTokenSource();
            var queue = new ObservingQueue(db, new PostgresJobQueue(db), failAfterInsert,
                cancelAfterInsert ? cancellation : null);
            var scheduler = new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now));
            if (cancelAfterInsert)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scheduler.RunOnceAsync(false, true, cancellation.Token));
            else if (failAfterInsert)
                await Assert.ThrowsAsync<InjectedEnqueueFailure>(() => scheduler.RunOnceAsync(false, true, cancellation.Token));
            else
                Assert.Equal(1, (await scheduler.RunOnceAsync(false, true, cancellation.Token)).ScheduledBatches);

            Assert.True(queue.PolicyObserved);
            Assert.Null(db.Database.CurrentTransaction);
            Assert.Equal("on", await ReadSettingAsync(db, "enable_bitmapscan"));
            Assert.Equal("on", await ReadSettingAsync(db, "jit"));
            Assert.Equal(failAfterInsert || cancelAfterInsert ? 0 : 1, await db.Jobs.CountAsync());
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("RESET enable_bitmapscan; RESET jit;");
            await db.Database.CloseConnectionAsync();
        }
    }

    [Fact]
    public async Task ComparableLatestCcuPreservesMissingFirstOrderAndReserveBoundary()
    {
        DateTime now = TestNow();
        await using var db = fixture.CreateContext();
        await AddOriginsAsync(db, now, 9);
        foreach (long id in new long[] { 5, 8, 9 })
            await AddReserveAsync(db, id, now);

        db.GameObservations.Add(Observation(2, now.AddMinutes(-20), now));
        db.GameObservations.Add(Observation(3, now.AddMinutes(-1), now));
        db.GameObservations.Add(Observation(4, now.AddMinutes(-1), now));
        db.GameObservations.Add(Observation(4, now.AddMinutes(-1), now));
        db.GameObservations.Add(Observation(5, now.AddHours(-25), now));
        db.GameObservations.Add(Observation(5, now.AddHours(1), now));
        db.GameObservations.Add(Observation(8, now.AddHours(-23), now));
        db.GameObservations.Add(Observation(9, now.AddHours(-24), now));

        // Each newer point is unsuitable for global instantaneous Roblox CCU.
        Action<GameObservationRow>[] invalidDimensions =
        [
            row => row.SourceId = "youtube",
            row => row.EntityKind = "video",
            row => row.MetricKey = "visits",
            row => row.UnitScale = "count",
            row => row.DataQuality = "manual",
            row => row.Region = "US",
            row => row.Language = "en",
            row => row.Value = -1,
            row => row.Value = 33.5m,
            row => row.WindowStartUtc = row.ObservedAtUtc.AddMinutes(-1),
            row => row.WindowEndUtc = row.ObservedAtUtc.AddMinutes(1)
        ];
        foreach (Action<GameObservationRow> change in invalidDimensions)
        {
            GameObservationRow row = Observation(2, now.AddMinutes(-1), now);
            change(row);
            db.GameObservations.Add(row);
        }
        db.GameObservations.Add(ExpiredObservation(2, now));
        db.GameObservations.Add(ExpiredObservation(6, now));
        GameObservationRow onlyForeign = Observation(7, now.AddMinutes(-1), now);
        onlyForeign.SourceId = "youtube";
        db.GameObservations.Add(onlyForeign);
        await db.SaveChangesAsync();

        var scheduler = new PostgresCatalogStatisticsScheduler(db, new PostgresJobQueue(db), new FixedClock(now));
        var outcome = await scheduler.RunOnceAsync(false, true, default);
        Assert.Equal(6, outcome.ConsideredGames);
        Assert.Equal(1, outcome.ScheduledBatches);
        var job = Assert.Single(await db.Jobs.AsNoTracking().ToArrayAsync());
        var payload = JsonSerializer.Deserialize<CatalogStatisticsJobPayload>(job.PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(payload);
        // Missing/expired-only first, then 25h reserve, inclusive 24h reserve, then stale active.
        Assert.Equal(new long[] { 1, 6, 7, 5, 9, 2 }, payload.UniverseIds);
        Assert.Equal(CatalogStatisticsJobPayload.JobType, job.JobType);
        Assert.Equal("roblox", job.SourceId);
        Assert.Equal(2, job.Priority);
        Assert.Equal(TimeSpan.FromDays(45), job.ExpiresAtUtc - job.PersistedAtUtc);
        Assert.Equal(0, (await scheduler.RunOnceAsync(false, true, default)).ScheduledBatches);
    }

    private static DateTime TestNow()
    {
        DateTime now = DateTime.UtcNow;
        long roundTicks = TimeSpan.FromMinutes(5).Ticks;
        return new DateTime(now.Ticks / roundTicks * roundTicks, DateTimeKind.Utc).AddSeconds(-30);
    }

    private static Task AddOriginsAsync(TrendsDbContext db, DateTime now, int count) =>
        new PostgresDiscoveryCatalog(db).IngestAsync(Enumerable.Range(1, count).Select(id =>
            new DiscoveryOrigin(id, "roblox_search", Guid.NewGuid().ToString("N").PadLeft(64, '0'),
                now.AddMinutes(-1), "{\"Name\":\"Scheduling fixture\"}")).ToArray(), null, default);

    private static Task AddReserveAsync(TrendsDbContext db, long id, DateTime now) =>
        db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO candidate_monitor_snapshots
                (id,universe_id,mode,reason,qualification_status,qualification_policy_version,
                 mode_since_utc,persisted_at_utc,next_due_at_utc,expires_at_utc)
            VALUES ({Guid.NewGuid()},{id},'reserve','fixture','undetermined','fixture',
                {now},{now},{now.AddHours(24)},{now.AddDays(2)})
            """);

    private static GameObservationRow Observation(long id, DateTime at, DateTime persisted) => new()
    {
        Id = Guid.NewGuid(), UniverseId = id, SourceId = "roblox", EntityKind = "game",
        ExternalEntityId = id.ToString(CultureInfo.InvariantCulture),
        SemanticKey = Guid.NewGuid().ToString("N"), PayloadHash = Guid.NewGuid().ToString("N"),
        MetricKey = "ccu", Value = 33, UnitScale = "concurrent_players",
        WindowStartUtc = at, WindowEndUtc = at, ObservedAtUtc = at, CollectedAtUtc = at,
        DataQuality = "observed", Provenance = "fixture://statistics-scheduling", AdapterVersion = "fixture-v1",
        PersistedAtUtc = persisted, ExpiresAtUtc = persisted.AddDays(2)
    };

    private static GameObservationRow ExpiredObservation(long id, DateTime now)
    {
        GameObservationRow row = Observation(id, now.AddMinutes(-1), now.AddDays(-2));
        row.ExpiresAtUtc = now.AddSeconds(-1);
        return row;
    }

    private static async Task<string> ReadSettingAsync(TrendsDbContext db, string setting)
    {
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT current_setting(@setting);";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "setting";
        parameter.Value = setting;
        command.Parameters.Add(parameter);
        return Assert.IsType<string>(await command.ExecuteScalarAsync());
    }

    private sealed class FixedClock(DateTime now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class InjectedEnqueueFailure : Exception { }

    private sealed class ObservingQueue(TrendsDbContext db, IJobQueue inner, bool failAfterInsert,
        CancellationTokenSource? cancelAfterInsert) : IJobQueue
    {
        public bool PolicyObserved { get; private set; }

        public async Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken)
        {
            Assert.NotNull(db.Database.CurrentTransaction);
            Assert.Equal("off", await ReadSettingAsync(db, "enable_bitmapscan"));
            Assert.Equal("off", await ReadSettingAsync(db, "jit"));
            PolicyObserved = true;
            Guid result = await inner.EnqueueAsync(request, cancellationToken);
            if (failAfterInsert) throw new InjectedEnqueueFailure();
            cancelAfterInsert?.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }

        public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner,
            TimeSpan leaseDuration, CancellationToken cancellationToken) =>
            inner.ClaimAsync(allowedJobTypes, sourceId, owner, leaseDuration, cancellationToken);

        public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration,
            string? checkpointJson, CancellationToken cancellationToken) =>
            inner.RenewAsync(jobId, leaseToken, leaseDuration, checkpointJson, cancellationToken);

        public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) =>
            inner.CompleteAsync(jobId, leaseToken, resultId, cancellationToken);

        public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable,
            TimeSpan retryDelay, CancellationToken cancellationToken) =>
            inner.FailOrRetryAsync(jobId, leaseToken, errorCode, retryable, retryDelay, cancellationToken);
    }
}
