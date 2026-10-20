using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ChartsMonitoringSchedulerTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => fixture.ResetAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task BootstrapRepeatAndRestartScheduleOneDailyDiscoveryOfEachKindWithoutBackfill()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var service = Service(db, now);
        var first = await service.RunOnceAsync(default);
        var second = await service.RunOnceAsync(default);
        Assert.True(first.DiscoveryEnqueued);
        Assert.Equal(0, first.TrackedGames);
        Assert.Equal(0, second.EnqueuedMeasurements);
        Assert.Single(await db.Jobs.Where(job => job.JobType == RobloxDiscoveryJobs.JobType).ToArrayAsync());
        Assert.Single(await db.Jobs.Where(job => job.JobType == RobloxDiscoveryJobs.GenreJobType).ToArrayAsync());
        Assert.Equal(2, await db.Jobs.CountAsync());
        Assert.Empty(await db.Jobs.Where(job => job.JobType == "collection").ToArrayAsync());

        await using var restartedDb = fixture.CreateContext();
        await Service(restartedDb, now).RunOnceAsync(default);
        Assert.Equal(2, await restartedDb.Jobs.CountAsync());

        // A restart after missed days schedules the current day, without replaying those days.
        await Service(restartedDb, now.AddDays(4)).RunOnceAsync(default);
        await Service(restartedDb, now.AddDays(4)).RunOnceAsync(default);
        var jobs = await restartedDb.Jobs.AsNoTracking().ToArrayAsync();
        Assert.Equal(4, jobs.Length);
        Assert.Equal(2, jobs.Count(job => job.JobType == RobloxDiscoveryJobs.JobType));
        Assert.Equal(2, jobs.Count(job => job.JobType == RobloxDiscoveryJobs.GenreJobType));
        Assert.All(jobs, job => Assert.Equal("roblox", job.SourceId));
        foreach (var job in jobs.Where(job => job.JobType == RobloxDiscoveryJobs.GenreJobType))
        {
            using var payload = JsonDocument.Parse(job.PayloadJson);
            Assert.Equal(2, payload.RootElement.GetProperty("version").GetInt32());
            Assert.Equal("all", payload.RootElement.GetProperty("country").GetString());
            Assert.Equal("all", payload.RootElement.GetProperty("device").GetString());
        }
    }

    [Fact]
    public async Task DiscoveryFeedsExactlyOneMeasurementPerIdAndCurrentSlotOnly()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var queue = new PostgresJobQueue(db);
        var scheduler = Service(db, now);
        await scheduler.RunOnceAsync(default);
        JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync([RobloxDiscoveryJobs.JobType], "roblox", "test", TimeSpan.FromMinutes(1), default));
        Assert.True(await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(
            lease.JobId, lease.LeaseToken, Run(lease.JobId, now), default));

        var scheduled = await scheduler.RunOnceAsync(default);
        Assert.Equal(2, scheduled.TrackedGames);
        Assert.Equal(2, scheduled.EnqueuedMeasurements);
        Assert.Equal(0, scheduled.UnverifiableAbsences);
        Assert.Equal(0, (await scheduler.RunOnceAsync(default)).EnqueuedMeasurements);
        Assert.Equal(2, await db.Jobs.CountAsync(job => job.JobType == "collection"));
        Assert.Equal(2, await db.Database.SqlQueryRaw<long>("SELECT universe_id AS \"Value\" FROM roblox_chart_tracking_snapshots").Distinct().CountAsync());
        Assert.False(await db.GameObservations.AnyAsync());

        DateTime future = now.AddDays(3);
        var futureScheduler = Service(db, future);
        Assert.Equal(2, (await futureScheduler.RunOnceAsync(default)).EnqueuedMeasurements);
        Assert.Equal(4, await db.Jobs.CountAsync(job => job.JobType == "collection"));
        Assert.Equal(0, (await futureScheduler.RunOnceAsync(default)).EnqueuedMeasurements);
        Assert.Equal(2, await db.Jobs.CountAsync(job => job.JobType == RobloxDiscoveryJobs.JobType));
        Assert.Equal(2, await db.Jobs.CountAsync(job => job.JobType == RobloxDiscoveryJobs.GenreJobType));
        // No synthetic intermediate six-hour measurements were enqueued.
    }

    [Fact]
    public async Task ExpiredChartMembershipCannotProveAbsenceAndOldSnapshotTtlIsNotExtended()
    {
        DateTime now = DateTime.UtcNow;
        await using var db = fixture.CreateContext();
        var queue = new PostgresJobQueue(db);
        await Service(db, now).RunOnceAsync(default);
        JobLease lease = Assert.IsType<JobLease>(await queue.ClaimAsync([RobloxDiscoveryJobs.JobType], "roblox", "test", TimeSpan.FromMinutes(1), default));
        Assert.True(await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId,
            lease.LeaseToken, Run(lease.JobId, now), default));
        await Service(db, now).RunOnceAsync(default);
        var before = await db.Database.SqlQueryRaw<DateTime>(
            "SELECT expires_at_utc AS \"Value\" FROM roblox_chart_tracking_snapshots ORDER BY persisted_at_utc LIMIT 1")
            .SingleAsync();
        var later = await Service(db, now.AddDays(31)).RunOnceAsync(default);
        Assert.Equal(2, later.UnverifiableAbsences);
        Assert.Equal(2, later.TrackedGames);
        var after = await db.Database.SqlQueryRaw<DateTime>(
            "SELECT expires_at_utc AS \"Value\" FROM roblox_chart_tracking_snapshots ORDER BY persisted_at_utc LIMIT 1")
            .SingleAsync();
        Assert.Equal(before, after);
        Assert.Equal(4, await db.Database.SqlQueryRaw<long>(
            "SELECT universe_id AS \"Value\" FROM roblox_chart_tracking_snapshots").CountAsync());
    }

    private static PostgresChartsMonitoring Service(TrendsDbContext db, DateTime time) =>
        new(db, new PostgresJobQueue(db), new FixedClock(time),
            new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));

    private static RobloxDiscoveryRunDto Run(Guid id, DateTime now)
    {
        DateTime fetched = now.AddSeconds(-2);
        var top = new RobloxDiscoveryChartDto("top-trending", "Trending", "available", "returned_slice_no_pagination",
            null, "device=all,country=all", fetched, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1,
            null, false, [new RobloxDiscoveryGameDto(100, 101, 1, "First", null, null, null, null, false)]);
        var coming = new RobloxDiscoveryChartDto("up-and-coming", "Coming", "available", "returned_slice_no_pagination",
            null, "device=all,country=all", fetched, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1,
            null, false, [new RobloxDiscoveryGameDto(100, 101, 1, "First", null, null, null, null, false),
                new RobloxDiscoveryGameDto(200, 201, 2, "Second", null, null, null, null, false)]);
        return new RobloxDiscoveryRunDto(id, "roblox", "roblox-charts-v1.0", "all", "all",
            now.AddMinutes(-1), now, "completed", [top, coming], [100, 200]);
    }

    private sealed class FixedClock(DateTime time) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(time, TimeSpan.Zero);
    }
}
