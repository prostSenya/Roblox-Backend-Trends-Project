using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class OperationalControlStateRetentionTests(PostgresFixture fixture)
	: IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ExpiredApplicationEventsDoNotResetControlRevisionOrCommitWatermark()
	{
		await using var db = fixture.CreateContext();
		var control = new PostgresSchedulerControl(db);
		SchedulerControlState initial = await control.ReadAsync(default);
		SchedulerControlState paused = Assert.IsType<SchedulerControlState>(await control.TryUpdateAsync(
			new SchedulerControlUpdate(false, false, false, false, initial.Revision), default));
		await db.Database.ExecuteSqlRawAsync("""
			UPDATE scheduler_control SET updated_at_utc = updated_at_utc - INTERVAL '46 days';
			SELECT append_monitoring_event('control-ttl:old', 'job_queued', 'info', 'retention_fixture',
				NULL,NULL,NULL,NULL,NULL,NULL,clock_timestamp());
			""");
		long beforeId = await ClockAsync(db);
		var events = new PostgresMonitoringEventReader(db, TimeProvider.System);
		MonitoringEventPage before = await events.ReadAsync(new MonitoringEventsQuery(null, null, null, null, null), default);
		Assert.NotEmpty(before.Items);
		Assert.NotNull(before.PollCursor);
		await db.Database.ExecuteSqlRawAsync("""
			UPDATE monitoring_events SET occurred_at_utc=occurred_at_utc-INTERVAL '46 days',
				recorded_at_utc=recorded_at_utc-INTERVAL '46 days', expires_at_utc=expires_at_utc-INTERVAL '46 days'
			""");

		Assert.Empty((await events.ReadAsync(new MonitoringEventsQuery(null, null, null, null, null), default)).Items);
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default))["monitoring_events"]);
		Assert.Equal(beforeId, await ClockAsync(db));
		Assert.Equal(paused.Revision, (await control.ReadAsync(default)).Revision);
		Assert.Null(await control.TryUpdateAsync(new SchedulerControlUpdate(true, true, true, true, initial.Revision), default));
		await Assert.ThrowsAsync<MonitoringEventCursorExpiredException>(() => events.ReadAsync(
			new MonitoringEventsQuery(null, null, null, null, null, Cursor: before.PollCursor), default));

		await db.Database.ExecuteSqlRawAsync("""
			SELECT append_monitoring_event('control-ttl:new', 'job_queued', 'info', 'retention_fixture',
				NULL,NULL,NULL,NULL,NULL,NULL,clock_timestamp())
			""");
		Assert.True(Assert.Single((await events.ReadAsync(new MonitoringEventsQuery(null, null, null, null, null), default)).Items).EventId > beforeId);
		Assert.All((await new PostgresRetentionCleanup(db).DeleteExpiredAsync(10, default)).Values, count => Assert.Equal(0, count));
	}

	[Fact]
	public async Task ConcurrentSchedulerUpdatesStillHaveOneWinnerAfterOldTechnicalTimestamp()
	{
		await using var seed = fixture.CreateContext();
		await seed.Database.ExecuteSqlRawAsync("UPDATE scheduler_control SET updated_at_utc=statement_timestamp()-INTERVAL '46 days'");
		long revision = (await new PostgresSchedulerControl(seed).ReadAsync(default)).Revision;
		await using var first = fixture.CreateContext();
		await using var second = fixture.CreateContext();
		SchedulerControlState?[] results = await Task.WhenAll(
			new PostgresSchedulerControl(first).TryUpdateAsync(new SchedulerControlUpdate(false, false, false, false, revision), default),
			new PostgresSchedulerControl(second).TryUpdateAsync(new SchedulerControlUpdate(true, false, true, false, revision), default));
		SchedulerControlState winner = Assert.IsType<SchedulerControlState>(Assert.Single(results, result => result is not null));
		Assert.Single(results, result => result is null);
		Assert.Equal(revision + 1, winner.Revision);
		Assert.Equal(winner, await new PostgresSchedulerControl(seed).ReadAsync(default));
	}

	private static Task<long> ClockAsync(TrendsDbContext db) => db.Database.SqlQueryRaw<long>(
		"SELECT last_id AS \"Value\" FROM monitoring_event_clock WHERE singleton_id=1").SingleAsync();
}
