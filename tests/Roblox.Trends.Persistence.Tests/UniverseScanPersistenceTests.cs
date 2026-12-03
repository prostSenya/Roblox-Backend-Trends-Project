using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class UniverseScanPersistenceTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);
	public async Task InitializeAsync()
	{
		await fixture.ResetAsync();
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlRawAsync("TRUNCATE universe_scan_candidates");
	}
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task RestartCannotOverlapAndLostLeaseCannotPersistZeroOnlineOrAdvanceCursor()
	{
		await using var db = fixture.CreateContext();
		var options = Options();
		var scheduler = Scheduler(db, DateTime.UtcNow);
		UniverseScanScheduleOutcome first = await scheduler.RunOnceAsync(options, default);
		Assert.True(first.Scheduled);
		Assert.Equal("batch_pending", (await Scheduler(db, DateTime.UtcNow).RunOnceAsync(options, default)).Reason);
		var queue = new PostgresJobQueue(db);
		JobLease lease = (await queue.ClaimSpecificAsync(first.JobId!.Value, UniverseScanJobPayload.JobType,
			"roblox", "test", TimeSpan.FromMinutes(2), default))!;
		var handler = Handler(db, Batch(102));
		Assert.False(await handler.ExecuteAsync(lease with { LeaseToken = Guid.NewGuid() }, default));
		Assert.Empty(await db.Games.ToArrayAsync());
		Assert.Empty(await db.GameObservations.ToArrayAsync());
		Assert.Equal(0, await ScalarAsync(db, "SELECT count(*) FROM universe_scan_candidates"));
		Assert.True(await handler.ExecuteAsync(lease, default));
		Assert.Equal(102, Assert.Single(await db.Games.ToArrayAsync()).UniverseId);
		Assert.Equal(2, await db.GameObservations.CountAsync());
		Assert.All(await db.GameObservations.ToArrayAsync(), point => Assert.Equal(0, point.Value));
		Assert.Equal(1, await ScalarAsync(db, "SELECT count(*) FROM universe_scan_candidates"));
		Assert.Equal(UniverseScanJobPayload.SourceId,
			Assert.Single(await new PostgresDiscoveryCatalog(db).GetOriginsAsync(102, 10, default)).SourceId);
		var job = await db.Jobs.AsNoTracking().SingleAsync();
		UniverseScanCheckpoint checkpoint = JsonSerializer.Deserialize<UniverseScanCheckpoint>(job.CheckpointJson!, s_json)!;
		Assert.Equal(151, checkpoint.NextUniverseId);
		Assert.Equal(102, checkpoint.LastFoundUniverseId);
		Assert.Equal(49, checkpoint.MissingUniverseIds.Length);
		Assert.DoesNotContain(102, checkpoint.MissingUniverseIds);
	}

	[Fact]
	public async Task EmptyRangesDoNotStopAtFirstHoleAndTailIsRetriedOnNextDay()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options(empty: 2);
		UniverseScanScheduleOutcome first = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, first.JobId!.Value, Batch());
		UniverseScanScheduleOutcome second = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(second.Scheduled);
		Assert.Equal(151, (await PayloadAsync(db, second.JobId!.Value)).UniverseIds[0]);
		await CompleteAsync(db, second.JobId.Value, Batch());
		Assert.False((await Scheduler(db, now).RunOnceAsync(options, default)).Scheduled);
		UniverseScanScheduleOutcome tomorrow = await Scheduler(db, now.AddDays(1)).RunOnceAsync(options, default);
		Assert.True(tomorrow.Scheduled);
		Assert.Equal(101, (await PayloadAsync(db, tomorrow.JobId!.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task LateConfirmedUpperIdentityUnblocksLongGapAndDailyRolloverDoesNotRestartIt()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options(maximum: 3, empty: 2);
		var first = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, first.JobId!.Value, Batch());
		var second = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, second.JobId!.Value, Batch());
		Assert.False((await Scheduler(db, now).RunOnceAsync(options, default)).Scheduled);

		// Ordinary discovery confirms a higher Universe ID after this scanner paused.
		await new PostgresObservationStore(db).SaveAsync(new GameMetadata(900, null,
			"New upper seed", "Creator"), [], default);
		var unblocked = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(unblocked.Scheduled);
		Assert.Equal(201, (await PayloadAsync(db, unblocked.JobId!.Value)).UniverseIds[0]);
		await CompleteAsync(db, unblocked.JobId.Value, Batch());
		Assert.Equal("daily_forward_limit", (await Scheduler(db, now).RunOnceAsync(options, default)).Reason);

		var tomorrow = await Scheduler(db, now.AddDays(1)).RunOnceAsync(options, default);
		Assert.True(tomorrow.Scheduled);
		Assert.Equal(251, (await PayloadAsync(db, tomorrow.JobId!.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task DailyForwardCapSurvivesSchedulerRestartAndResetsOnlyForNewUtcDay()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options(maximum: 1);
		UniverseScanScheduleOutcome first = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, first.JobId!.Value, Batch(150));
		Assert.Equal("daily_forward_limit", (await Scheduler(db, now).RunOnceAsync(options, default)).Reason);
		var tomorrow = await Scheduler(db, now.AddDays(1)).RunOnceAsync(options, default);
		Assert.True(tomorrow.Scheduled);
		Assert.Equal(151, (await PayloadAsync(db, tomorrow.JobId!.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task ExhaustedBatchIsNotReportedAsNewWorkOrSkipped()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options();
		var first = await Scheduler(db, now).RunOnceAsync(options, default);
		var queue = new PostgresJobQueue(db);
		JobLease lease = (await queue.ClaimSpecificAsync(first.JobId!.Value, UniverseScanJobPayload.JobType,
			"roblox", "test", TimeSpan.FromMinutes(2), default))!;
		Assert.True(await queue.FailOrRetryAsync(lease.JobId, lease.LeaseToken,
			"invalid_source_response", false, TimeSpan.Zero, default));
		var repeated = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.False(repeated.Scheduled);
		Assert.Equal("failed_batch_waits_next_day", repeated.Reason);
		Assert.Equal(1, await db.Jobs.CountAsync());
		var tomorrow = await Scheduler(db, now.AddDays(1)).RunOnceAsync(options, default);
		Assert.True(tomorrow.Scheduled);
		Assert.Equal(101, (await PayloadAsync(db, tomorrow.JobId!.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task RecheckUsesOriginalMissingFactsWithoutMovingTheForwardCursor()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options(rechecks: 1);
		var first = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, first.JobId!.Value, Batch(150));
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET finished_at_utc={now.AddDays(-1)} WHERE job_id={first.JobId.Value}");
		var recheck = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(recheck.Scheduled);
		UniverseScanJobPayload payload = await PayloadAsync(db, recheck.JobId!.Value);
		Assert.True(payload.IsRecheck);
		Assert.Equal(first.JobId, payload.OriginalJobId);
		Assert.Equal(49, payload.UniverseIds.Length);
		Assert.DoesNotContain(150, payload.UniverseIds);
		await CompleteAsync(db, recheck.JobId.Value, Batch(101));
		var next = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(next.Scheduled);
		Assert.False((await PayloadAsync(db, next.JobId!.Value)).IsRecheck);
		Assert.Equal(151, (await PayloadAsync(db, next.JobId.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task RecheckExpiresRatherThanRenewingTheMissingIdAge()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var options = Options(rechecks: 1);
		var first = await Scheduler(db, now).RunOnceAsync(options, default);
		await CompleteAsync(db, first.JobId!.Value, Batch(150));
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET finished_at_utc={now.AddDays(-8)} WHERE job_id={first.JobId.Value}");
		var next = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(next.Scheduled);
		Assert.False((await PayloadAsync(db, next.JobId!.Value)).IsRecheck);
	}

	[Fact]
	public async Task MetadataWithoutMeasurementsCannotStartProbationOrManufactureZero()
	{
		await using var db = fixture.CreateContext();
		var first = await Scheduler(db, DateTime.UtcNow).RunOnceAsync(Options(), default);
		UniverseScanBatch batch = Batch(101) with { Observations = [] };
		await CompleteAsync(db, first.JobId!.Value, batch);
		Assert.Empty(await db.Games.ToArrayAsync());
		Assert.Empty(await db.GameObservations.ToArrayAsync());
		Assert.Equal(0, await ScalarAsync(db, "SELECT count(*) FROM universe_scan_candidates"));
		UniverseScanCheckpoint result = JsonSerializer.Deserialize<UniverseScanCheckpoint>(
			(await db.Jobs.AsNoTracking().SingleAsync()).CheckpointJson!, s_json)!;
		Assert.Contains(101, result.MissingUniverseIds);
	}

	[Fact]
	public async Task MissingCreatorMetadataLeavesTheIdentityForRecheckWithoutAbortingValidNeighbors()
	{
		await using var db = fixture.CreateContext();
		var first = await Scheduler(db, DateTime.UtcNow).RunOnceAsync(Options(), default);
		UniverseScanBatch batch = Batch(101, 102);
		batch = batch with { Entities = batch.Entities.Select(entity => entity.ExternalEntityId == "102"
			? entity with { DeveloperName = null } : entity).ToArray() };
		await CompleteAsync(db, first.JobId!.Value, batch);
		Assert.Equal(101, Assert.Single(await db.Games.ToArrayAsync()).UniverseId);
		Assert.Equal(2, await db.GameObservations.CountAsync());
		Assert.Equal(0, await ScalarAsync(db, "SELECT count(*) FROM universe_scan_candidates WHERE universe_id=102"));
		Assert.Empty(await new PostgresDiscoveryCatalog(db).GetOriginsAsync(102, 10, default));
		UniverseScanCheckpoint result = JsonSerializer.Deserialize<UniverseScanCheckpoint>(
			(await db.Jobs.AsNoTracking().SingleAsync()).CheckpointJson!, s_json)!;
		Assert.Contains(102, result.MissingUniverseIds);
		Assert.DoesNotContain(101, result.MissingUniverseIds);
	}

	[Fact]
	public async Task AutomaticSeedUsesUniverseIdentityAndNeverTheLargerPlaceIdentity()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		await new PostgresObservationStore(db).SaveAsync(new GameMetadata(500, 99999999999999,
			"Seed", "Creator"), [], default);
		var options = new UniverseScanOptions { Enabled = true, MaximumRecheckBatchesPerDay = 0 };
		var scheduled = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.True(scheduled.Scheduled);
		Assert.Equal(501, (await PayloadAsync(db, scheduled.JobId!.Value)).UniverseIds[0]);
	}

	[Fact]
	public async Task FailedFirstAutoSeedAttemptKeepsItsRangeWhenOtherDiscoveryAdvancesTheMaximum()
	{
		await using var db = fixture.CreateContext();
		DateTime now = DateTime.UtcNow;
		var store = new PostgresObservationStore(db);
		await store.SaveAsync(new GameMetadata(100, null, "Initial seed", "Creator"), [], default);
		var options = new UniverseScanOptions { Enabled = true, MaximumRecheckBatchesPerDay = 0 };
		var first = await Scheduler(db, now).RunOnceAsync(options, default);
		var queue = new PostgresJobQueue(db);
		var lease = (await queue.ClaimSpecificAsync(first.JobId!.Value, UniverseScanJobPayload.JobType,
			"roblox", "test", TimeSpan.FromMinutes(2), default))!;
		Assert.True(await queue.FailOrRetryAsync(lease.JobId, lease.LeaseToken, "source_timeout", false, TimeSpan.Zero, default));
		await store.SaveAsync(new GameMetadata(1000, null, "Independent discovery", "Creator"), [], default);
		var sameDay = await Scheduler(db, now).RunOnceAsync(options, default);
		Assert.False(sameDay.Scheduled);
		Assert.Equal("failed_batch_waits_next_day", sameDay.Reason);
		var tomorrow = await Scheduler(db, now.AddDays(1)).RunOnceAsync(options, default);
		Assert.True(tomorrow.Scheduled);
		Assert.Equal(101, (await PayloadAsync(db, tomorrow.JobId!.Value)).UniverseIds[0]);
	}

	private static UniverseScanOptions Options(int maximum = 2000, int rechecks = 0, int empty = 4) => new()
	{
		Enabled = true, StartingUniverseId = 100, MaximumBatchesPerDay = maximum,
		MaximumRecheckBatchesPerDay = rechecks, EmptyBatchesBeforePause = empty
	};

	private static PostgresUniverseScanScheduler Scheduler(TrendsDbContext db, DateTime now) =>
		new(db, new PostgresJobQueue(db), new FixedClock(now));

	private static UniverseScanJobHandler Handler(TrendsDbContext db, UniverseScanBatch batch) => new(new Source(batch),
		new PostgresUniverseScanStore(db, new PostgresObservationStore(db), new PostgresDiscoveryCatalog(db),
			new PostgresUniverseCandidateRegistry(db, TimeProvider.System), new PostgresJobQueue(db)));

	private static async Task CompleteAsync(TrendsDbContext db, Guid jobId, UniverseScanBatch batch)
	{
		JobLease lease = (await new PostgresJobQueue(db).ClaimSpecificAsync(jobId, UniverseScanJobPayload.JobType,
			"roblox", "test", TimeSpan.FromMinutes(2), default))!;
		Assert.True(await Handler(db, batch).ExecuteAsync(lease, default));
	}

	private static async Task<UniverseScanJobPayload> PayloadAsync(TrendsDbContext db, Guid jobId) =>
		JsonSerializer.Deserialize<UniverseScanJobPayload>((await db.Jobs.AsNoTracking().SingleAsync(row => row.JobId == jobId)).PayloadJson, s_json)!;

	private static UniverseScanBatch Batch(params long[] ids)
	{
		DateTime now = DateTime.UtcNow;
		return new(SourceAvailability.Available,
			ids.Select(id => new SourceEntity(id.ToString(CultureInfo.InvariantCulture), "game", "New game", null, DeveloperName: "Creator",
				MetadataObservedAtUtc: now, MetadataProvenance: "roblox-games-v1", MetadataQuality: "observed")).ToArray(),
			ids.SelectMany(id => new[]
			{
				new ObservationDto("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "ccu", 0, "concurrent_players",
					now, now, now, now, null, null, "observed", "test", "test"),
				new ObservationDto("roblox", id.ToString(CultureInfo.InvariantCulture), "game", "visits", 0, "count",
					now, now, now, now, null, null, "observed", "test", "test")
			}).ToArray());
	}

	private static async Task<long> ScalarAsync(TrendsDbContext db, string sql)
	{
		await db.Database.OpenConnectionAsync();
		await using var command = db.Database.GetDbConnection().CreateCommand();
		command.CommandText = sql;
		return (long)(await command.ExecuteScalarAsync())!;
	}

	private sealed class Source(UniverseScanBatch batch) : IUniverseScanSource
	{
		public Task<UniverseScanBatch> ReadAsync(IReadOnlyList<long> ids, CancellationToken cancellationToken) => Task.FromResult(batch);
	}

	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
	}
}
