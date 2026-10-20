using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class PersistenceTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly string[] s_tables = ["games", "game_observations", "external_entities", "external_observations", "classifications", "analysis_snapshots", "snapshot_rows", "jobs", "export_jobs", "notes", "search_imports", "roblox_discovery_runs"];

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task MigrationsAreRepeatableAndCreateAllApplicationTables()
	{
		await using var db = fixture.CreateContext();
		await db.Database.MigrateAsync();
		await db.Database.MigrateAsync();
		Assert.Equal(db.Database.GetMigrations(), await db.Database.GetAppliedMigrationsAsync());
		Assert.Empty(await db.Database.GetPendingMigrationsAsync());
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var command = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema='public' AND table_name = ANY(@tables)", connection);
		command.Parameters.AddWithValue("tables", s_tables);
		Assert.Equal(12L, await command.ExecuteScalarAsync());
	}

	[Fact]
	public async Task LifecycleMappingMatchesMigratedIndexAndBoundsConstraintNames()
	{
		await using var db = fixture.CreateContext();
		var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TrendLifecycleCaptureRow));
		Assert.NotNull(entity);
		var dayIndex = Assert.Single(entity.GetIndexes(), index => index.Properties.Select(property => property.Name)
			.SequenceEqual(new[] { nameof(TrendLifecycleCaptureRow.DayUtc), nameof(TrendLifecycleCaptureRow.LabelType),
				nameof(TrendLifecycleCaptureRow.Metric), nameof(TrendLifecycleCaptureRow.Days) }));
		var expiryIndex = Assert.Single(entity.GetIndexes(), index => index.Properties.Count == 1
			&& index.Properties[0].Name == nameof(TrendLifecycleCaptureRow.ExpiresAtUtc));
		Assert.True(dayIndex.IsUnique);
		Assert.Equal("ux_trend_lifecycle_capture_day", dayIndex.GetDatabaseName());
		Assert.Equal("ix_trend_lifecycle_capture_expiry", expiryIndex.GetDatabaseName());
		Assert.Contains(entity.GetCheckConstraints(), constraint => constraint.Name == "ck_trend_lifecycle_captures_bounds");

		string[] databaseIndexes = await db.Database.SqlQueryRaw<string>("""
			SELECT indexname AS "Value" FROM pg_indexes
			WHERE schemaname = 'public' AND tablename = 'trend_lifecycle_captures'
			""").ToArrayAsync();
		Assert.Contains(dayIndex.GetDatabaseName(), databaseIndexes);
		Assert.Contains(expiryIndex.GetDatabaseName(), databaseIndexes);
		string[] databaseChecks = await db.Database.SqlQueryRaw<string>("""
			SELECT conname AS "Value" FROM pg_constraint
			WHERE conrelid = 'public.trend_lifecycle_captures'::regclass AND contype = 'c'
			""").ToArrayAsync();
		Assert.Contains("ck_trend_lifecycle_captures_bounds", databaseChecks);
	}

	[Fact]
	public async Task ConcurrentClaimsAssignOneJobToOneOwner()
	{
		await using var seed = fixture.CreateContext();
		await new PostgresJobQueue(seed).EnqueueAsync(new("collect", "{}", "roblox"), default);
		var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
		{
			await using var db = fixture.CreateContext();
			return await new PostgresJobQueue(db).ClaimAsync(["collect"], "roblox", $"worker{index}", TimeSpan.FromMinutes(1), default);
		}));
		Assert.Single(claims, claim => claim is not null);
	}

	[Fact]
	public async Task ExpiredLeaseIsRecoveredAndOldOwnerCannotComplete()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}"), default);
		var first = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "first", TimeSpan.FromMinutes(1), default));
		await ExpireLeaseAsync(db, id);
		var second = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "second", TimeSpan.FromMinutes(1), default));
		Assert.NotEqual(first.LeaseToken, second.LeaseToken);
		Assert.Equal(2, second.AttemptCount);
		Assert.False(await queue.CompleteAsync(id, first.LeaseToken, null, default));
		Assert.True(await queue.CompleteAsync(id, second.LeaseToken, null, default));
		Assert.Equal("completed", (await new PostgresJobReader(db).GetAsync(id, default))!.Status);
	}

	[Fact]
	public async Task RetryBudgetTerminatesAndExhaustedCrashedJobIsFailed()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}", MaxAttempts: 1), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		Assert.True(await queue.FailOrRetryAsync(id, lease.LeaseToken, "temporary", true, TimeSpan.Zero, default));
		Assert.Equal("failed", (await new PostgresJobReader(db).GetAsync(id, default))!.Status);
		var crashed = await queue.EnqueueAsync(new("collect", "{}", MaxAttempts: 1), default);
		Assert.NotNull(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		await ExpireLeaseAsync(db, crashed);
		Assert.Null(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		Assert.Equal("attempts_exhausted", (await new PostgresJobReader(db).GetAsync(crashed, default))!.ErrorCode);
	}

	[Theory]
	[InlineData("renew")]
	[InlineData("complete")]
	[InlineData("ingestion")]
	[InlineData("snapshot")]
	public async Task LeaseExpiryWhileWaitingForRowLockRejectsTransitionAndWrites(string operation)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
		var cancellationToken = timeout.Token;
		await using var seed = fixture.CreateContext();
		var queue = new PostgresJobQueue(seed);
		var jobId = await queue.EnqueueAsync(new("collect", "{}"), cancellationToken);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "before-wait", TimeSpan.FromMinutes(1), cancellationToken));
		await seed.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET lease_until_utc = clock_timestamp() + INTERVAL '5 seconds' WHERE job_id = {jobId}", cancellationToken);
		await using var blocker = new NpgsqlConnection(fixture.ConnectionString);
		await blocker.OpenAsync(cancellationToken);
		await using var blockingTransaction = await blocker.BeginTransactionAsync(cancellationToken);
		await using (var rowLock = new NpgsqlCommand("SELECT job_id FROM jobs WHERE job_id = @id FOR UPDATE", blocker, blockingTransaction))
		{
			rowLock.Parameters.AddWithValue("id", jobId);
			await rowLock.ExecuteScalarAsync(cancellationToken);
		}
		await using var waitingDb = fixture.CreateContext();
		await waitingDb.Database.OpenConnectionAsync(cancellationToken);
		var processId = ((NpgsqlConnection)waitingDb.Database.GetDbConnection()).ProcessID;
		var waitingQueue = new PostgresJobQueue(waitingDb);
		var now = DateTime.UtcNow;
		Task<bool> pending = operation switch
		{
			"renew" => waitingQueue.RenewAsync(jobId, lease.LeaseToken, TimeSpan.FromMinutes(1), null, cancellationToken),
			"complete" => waitingQueue.CompleteAsync(jobId, lease.LeaseToken, null, cancellationToken),
			"ingestion" => new PostgresObservationStore(waitingDb).SaveAndCompleteAsync(jobId, lease.LeaseToken, Game(), [Observation()], cancellationToken),
			_ => new PostgresSnapshotStore(waitingDb).SaveAndCompleteAsync(jobId, lease.LeaseToken,
				new(Guid.NewGuid(), "v1", now, now.AddDays(-7), now, []), now.AddDays(1), "{}", cancellationToken)
		};
		await using (var observer = new NpgsqlConnection(fixture.ConnectionString))
		{
			await observer.OpenAsync(cancellationToken);
			await using var status = new NpgsqlCommand("SELECT wait_event_type = 'Lock' FROM pg_stat_activity WHERE pid = @pid", observer);
			status.Parameters.AddWithValue("pid", processId);
			while (await status.ExecuteScalarAsync(cancellationToken) is not true)
			{
				Assert.False(pending.IsCompleted, "The transition must actually wait for the locked job row.");
				await Task.Delay(TimeSpan.FromMilliseconds(10), cancellationToken);
			}
		}
		await using (var beforeExpiry = new NpgsqlCommand("SELECT lease_until_utc > clock_timestamp() FROM jobs WHERE job_id = @id", blocker, blockingTransaction))
		{
			beforeExpiry.Parameters.AddWithValue("id", jobId);
			Assert.Equal(true, await beforeExpiry.ExecuteScalarAsync(cancellationToken));
		}
		await using (var expire = new NpgsqlCommand("SELECT pg_sleep(GREATEST(0, EXTRACT(EPOCH FROM (lease_until_utc - clock_timestamp()))) + 0.05) FROM jobs WHERE job_id = @id", blocker, blockingTransaction))
		{
			expire.Parameters.AddWithValue("id", jobId);
			await expire.ExecuteNonQueryAsync(cancellationToken);
		}
		await blockingTransaction.CommitAsync(cancellationToken);
		Assert.False(await pending);
		Assert.Equal("running", (await new PostgresJobReader(seed).GetAsync(jobId, cancellationToken))!.Status);
		Assert.False(await seed.Games.AnyAsync(cancellationToken));
		Assert.False(await seed.GameObservations.AnyAsync(cancellationToken));
		Assert.False(await seed.AnalysisSnapshots.AnyAsync(cancellationToken));
		Assert.False(await seed.SnapshotRows.AnyAsync(cancellationToken));
	}

	[Fact]
	public async Task RenewSavesCheckpointAndRetryPreservesIt()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}"), default);
		var first = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		Assert.True(await queue.RenewAsync(id, first.LeaseToken, TimeSpan.FromMinutes(2), "{\"page\":2}", default));
		Assert.True(await queue.FailOrRetryAsync(id, first.LeaseToken, "temporary", true, TimeSpan.Zero, default));
		var retry = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		using var checkpoint = JsonDocument.Parse(retry.CheckpointJson!);
		Assert.Equal(2, checkpoint.RootElement.GetProperty("page").GetInt32());
		Assert.False(await queue.RenewAsync(id, first.LeaseToken, TimeSpan.FromMinutes(1), null, default));
	}

	[Fact]
	public async Task DuplicateObservationsDoNotExtendExpiryAndConflictsAreExplicit()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		var observation = Observation();
		Assert.Equal(1, (await store.SaveAsync(Game(), [observation], default)).Inserted);
		var expiry = await db.GameObservations.Select(row => row.ExpiresAtUtc).SingleAsync();
		Assert.Equal(1, (await store.SaveAsync(Game(), [observation with { CollectedAtUtc = observation.CollectedAtUtc.AddMinutes(1) }], default)).Duplicates);
		Assert.Single((await store.SaveAsync(null, [observation with { Value = 999 }], default)).ConflictKeys);
		Assert.Equal(expiry, await db.GameObservations.Select(row => row.ExpiresAtUtc).SingleAsync());
		Assert.Equal(observation.Value, await db.GameObservations.Select(row => row.Value).SingleAsync());
	}

	[Fact]
	public async Task ConcurrentDuplicateIngestionKeepsOneObservation()
	{
		var observation = Observation();
		var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
		{
			await using var db = fixture.CreateContext();
			return await new PostgresObservationStore(db).SaveAsync(Game(), [observation], default);
		}));
		Assert.Equal(1, results.Sum(result => result.Inserted));
		Assert.Equal(3, results.Sum(result => result.Duplicates));
	}

	[Fact]
	public async Task FencedIngestionRollsBackConflictsAndRejectsStaleOwner()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		var observation = Observation();
		await store.SaveAsync(Game(), [observation], default);
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAndCompleteAsync(id, lease.LeaseToken, Game() with { Name = "uncommitted" }, [observation with { Value = 999 }], default));
		Assert.Equal("Game", await db.Games.Select(row => row.Name).SingleAsync());
		Assert.Equal("running", (await new PostgresJobReader(db).GetAsync(id, default))!.Status);
		await ExpireLeaseAsync(db, id);
		Assert.False(await store.SaveAndCompleteAsync(id, lease.LeaseToken, new(2, null, "second", "developer"), [Observation(2)], default));
		Assert.False(await db.Games.AnyAsync(row => row.UniverseId == 2));
	}

	[Fact]
	public async Task SuccessfulFencedIngestionCommitsStatusAndObservationsTogether()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["collect"], null, "worker", TimeSpan.FromMinutes(1), default));
		Assert.True(await new PostgresObservationStore(db).SaveAndCompleteAsync(id, lease.LeaseToken, Game(), [Observation()], default));
		Assert.Single(await db.GameObservations.ToListAsync());
		Assert.Equal("completed", (await new PostgresJobReader(db).GetAsync(id, default))!.Status);
	}

	[Fact]
	public async Task ExpiredMetadataDoesNotDeleteFreshFactsAndCanBeReplacedFromFreshResponse()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		await store.SaveAsync(Game(), [Observation()], default);
		await AgeAsync(db, "games");
		Assert.False(await db.Games.AnyAsync());
		Assert.Single(await db.GameObservations.ToListAsync());
		await new PostgresRetentionCleanup(db).DeleteExpiredAsync(100, default);
		Assert.Single(await db.GameObservations.ToListAsync());
		await store.SaveAsync(Game() with { Name = "Fresh" }, [], default);
		Assert.Equal("Fresh", await db.Games.Select(row => row.Name).SingleAsync());
	}

	[Fact]
	public async Task CutoffIsExclusiveAndRetentionUpdatesAreRejected()
	{
		var cutoff = DateTime.UtcNow.AddHours(1);
		cutoff = new DateTime(cutoff.Ticks / 10 * 10, DateTimeKind.Utc);
		await using (var db = fixture.CreateContext())
		{
			db.Games.Add(new GameRow { UniverseId = 1, Name = "Boundary", DeveloperName = "developer", PersistedAtUtc = cutoff.AddDays(-45), ExpiresAtUtc = cutoff, FirstSeenAtUtc = cutoff.AddDays(-45) });
			await db.SaveChangesAsync();
		}
		await using var before = fixture.CreateContext(new FixedClock(cutoff.AddMilliseconds(-1)));
		await using var equal = fixture.CreateContext(new FixedClock(cutoff));
		await using var after = fixture.CreateContext(new FixedClock(cutoff.AddMilliseconds(1)));
		Assert.Single(await before.Games.ToListAsync());
		Assert.Empty(await equal.Games.ToListAsync());
		Assert.Empty(await after.Games.ToListAsync());
		var game = await before.Games.SingleAsync();
		game.ExpiresAtUtc = game.ExpiresAtUtc.AddHours(1);
		await Assert.ThrowsAsync<InvalidOperationException>(() => before.SaveChangesAsync());
	}

	[Fact]
	public async Task AllTablesHideExpiredRowsAndCleanupDeletesInBoundedBatches()
	{
		await using var db = fixture.CreateContext();
		await new PostgresObservationStore(db).SaveAsync(Game(), [Observation(), Observation() with { EntityKind = "video", ExternalEntityId = "video1", SourceId = "youtube" }], default);
		var jobId = await new PostgresJobQueue(db).EnqueueAsync(new("analysis", "{}"), default);
		var snapshotId = Guid.NewGuid();
		db.AnalysisSnapshots.Add(new AnalysisSnapshotRow { SnapshotId = snapshotId, AlgorithmVersion = "v1", CreatedAtUtc = DateTime.UtcNow, PeriodStartUtc = DateTime.UtcNow.AddDays(-7), PeriodEndUtc = DateTime.UtcNow });
		db.SnapshotRows.Add(new SnapshotResultRow { Id = Guid.NewGuid(), SnapshotId = snapshotId, EntityKind = "game", EntityId = "1" });
		db.ExportJobs.Add(new ExportJobRow { JobId = jobId, ReportId = snapshotId });
		db.Classifications.Add(new ClassificationRow { Id = Guid.NewGuid(), TargetKind = "game", TargetId = "1", LabelType = "mechanic", LabelValue = "coop", Confidence = "manual", Source = "researcher" });
		db.Notes.Add(new NoteRow { Id = Guid.NewGuid(), TargetKind = "game", TargetId = "1", Author = "researcher", Text = "note", CreatedAtUtc = DateTime.UtcNow });
		db.SearchImports.Add(new SearchImportRow
		{
			Id = Guid.NewGuid(), PayloadHash = new string('0', 64), ContextHash = new string('1', 64), RawCsvSha256 = new string('2', 64),
			RawCsv = "Day,test", ContentJson = "{}", SeriesCount = 1, PointCount = 1,
			PersistedAtUtc = DateTime.UtcNow.AddDays(-46), ExpiresAtUtc = DateTime.UtcNow.AddDays(-2)
		});
		await db.SaveChangesAsync();
		db.RobloxDiscoveryRuns.Add(new RobloxDiscoveryRunRow { Id = Guid.NewGuid(), Status = "unavailable", StartedAtUtc = DateTime.UtcNow.AddDays(-46), CompletedAtUtc = DateTime.UtcNow.AddDays(-46), ContentJson = "{}", PersistedAtUtc = DateTime.UtcNow.AddDays(-46), ExpiresAtUtc = DateTime.UtcNow.AddDays(-2) });
		await db.SaveChangesAsync();
		foreach (var table in new[] { "snapshot_rows", "export_jobs" }.Concat(s_tables.Except(["snapshot_rows", "export_jobs", "search_imports", "roblox_discovery_runs"])))
		{
			await AgeAsync(db, table);
		}
		Assert.False(await db.Games.AnyAsync());
		Assert.False(await db.GameObservations.AnyAsync());
		Assert.False(await db.ExternalEntities.AnyAsync());
		Assert.False(await db.ExternalObservations.AnyAsync());
		Assert.False(await db.Classifications.AnyAsync());
		Assert.False(await db.AnalysisSnapshots.AnyAsync());
		Assert.False(await db.SnapshotRows.AnyAsync());
		Assert.False(await db.Jobs.AnyAsync());
		Assert.False(await db.ExportJobs.AnyAsync());
		Assert.False(await db.Notes.AnyAsync());
		Assert.False(await db.SearchImports.AnyAsync());
		var result = await new PostgresRetentionCleanup(db).DeleteExpiredAsync(1, default);
		var retentionTables = await db.Database.SqlQueryRaw<string>("""
			SELECT table_name AS "Value" FROM information_schema.columns
			WHERE table_schema = 'public' AND column_name = 'expires_at_utc'
			""").ToArrayAsync();
		Assert.Equal(retentionTables.Order(), result.Keys.Order());
		Assert.All(result.Values, count => Assert.InRange(count, 0, 1));
		Assert.Equal(12, result.Values.Sum());
		foreach (var table in s_tables)
		{
			await using var connection = new NpgsqlConnection(fixture.ConnectionString);
			await connection.OpenAsync();
			await using var count = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
			Assert.Equal(0L, await count.ExecuteScalarAsync());
		}
		Assert.All((await new PostgresRetentionCleanup(db).DeleteExpiredAsync(1, default)).Values, count => Assert.Equal(0, count));
	}

	[Fact]
	public async Task CatalogPaginationFilteringAndObservationDetailsTranslateToPostgres()
	{
		await using var db = fixture.CreateContext();
		var store = new PostgresObservationStore(db);
		await store.SaveAsync(Game(), [Observation()], default);
		await store.SaveAsync(new(2, null, "Game", "developer"), [Observation(2)], default);
		db.Classifications.Add(new ClassificationRow { Id = Guid.NewGuid(), TargetKind = "game", TargetId = "1", LabelType = "mechanic", LabelValue = "coop", Confidence = "manual", Source = "researcher" });
		await db.SaveChangesAsync();
		var catalog = new PostgresTrendCatalog(db);
		var first = (await catalog.GetGamesAsync(new(new(1, 1), null, null, null), default)).Value!;
		var second = (await catalog.GetGamesAsync(new(new(2, 1), null, null, null), default)).Value!;
		Assert.Equal(2, first.TotalCount);
		Assert.Equal(1, Assert.Single(first.Items).UniverseId);
		Assert.Equal(2, Assert.Single(second.Items).UniverseId);
		Assert.Single((await catalog.GetGamesAsync(new(new(), "Gam", "coop", null), default)).Value!.Items);
		var details = (await catalog.GetGameAsync(new UniverseId(1), default)).Value!;
		Assert.Equal(100, Assert.Single(details.ObservationsSummary).LatestValue);
		Assert.Equal("coop", details.Game.MainMechanic);
		Assert.Equal(1, Assert.Single((await catalog.GetMechanicsAsync(new(), default)).Value!.Items).GameCount);
		Assert.Empty((await catalog.GetThemesAsync(new(), default)).Value!.Items);
	}

	[Fact]
	public async Task ExplicitJobIdentityIsIdempotentAndRejectsPayloadMismatch()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var request = new JobRequest("analysis", "{\"period\":\"7d\"}", JobId: Guid.NewGuid());
		var id = await queue.EnqueueAsync(request, default);
		Assert.Equal(id, await queue.EnqueueAsync(request, default));
		Assert.Single(await db.Jobs.ToListAsync());
		await Assert.ThrowsAsync<InvalidOperationException>(() => queue.EnqueueAsync(request with { PayloadJson = "{}" }, default));
	}

	[Fact]
	public async Task ClaimRespectsSourceAndExpiredJobsAreNeverClaimed()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("collect", "{}", "roblox"), default);
		Assert.Null(await queue.ClaimAsync(["collect"], "youtube", "worker", TimeSpan.FromMinutes(1), default));
		Assert.Null(await queue.ClaimAsync(["analysis"], null, "worker", TimeSpan.FromMinutes(1), default));
		await AgeAsync(db, "jobs");
		Assert.Null(await queue.ClaimAsync(["collect"], "roblox", "worker", TimeSpan.FromMinutes(1), default));
		Assert.Null(await new PostgresJobReader(db).GetAsync(id, default));
	}

	[Fact]
	public async Task NullableObservationDimensionsRemainDistinctFromRegionalMeasurements()
	{
		await using var db = fixture.CreateContext();
		var observation = Observation();
		var result = await new PostgresObservationStore(db).SaveAsync(Game(),
			[observation, observation, observation with { Region = "US" }, observation with { Language = "en" }], default);
		Assert.Equal(3, result.Inserted);
		Assert.Equal(1, result.Duplicates);
	}

	[Fact]
	public async Task CleanupLimitsEachTableBatchAndContinuesOnNextRun()
	{
		await using var db = fixture.CreateContext();
		for (var index = 0; index < 3; index++)
		{
			db.Notes.Add(new NoteRow { Id = Guid.NewGuid(), TargetKind = "game", TargetId = "1", Author = "researcher", Text = "note", CreatedAtUtc = DateTime.UtcNow });
		}
		await db.SaveChangesAsync();
		await AgeAsync(db, "notes");
		Assert.Equal(2, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(2, default))["notes"]);
		Assert.Equal(1, await db.Notes.IgnoreQueryFilters().CountAsync());
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(2, default))["notes"]);
	}

	[Fact]
	public async Task DatabaseRejectsRetentionLongerThanFortyFiveDays()
	{
		await using var db = fixture.CreateContext();
		var now = DateTime.UtcNow;
		db.Games.Add(new GameRow { UniverseId = 1, Name = "Game", DeveloperName = "developer", FirstSeenAtUtc = now, PersistedAtUtc = now, ExpiresAtUtc = now.AddDays(46) });
		var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
		Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
	}

	[Fact]
	public async Task SnapshotSaveRejectsExpiredInputsAndStaleLeaseWithoutWriting()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var id = await queue.EnqueueAsync(new("analysis", "{}"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "worker", TimeSpan.FromMinutes(1), default));
		var now = DateTime.UtcNow;
		var snapshot = new AnalysisSnapshotDto(Guid.NewGuid(), "v1", now, now.AddDays(-7), now, []);
		var store = new PostgresSnapshotStore(db);
		Assert.False(await store.SaveAndCompleteAsync(id, lease.LeaseToken, snapshot, now.AddSeconds(-1), "{}", default));
		await ExpireLeaseAsync(db, id);
		Assert.False(await store.SaveAndCompleteAsync(id, lease.LeaseToken, snapshot, now.AddDays(1), "{}", default));
		Assert.False(await db.AnalysisSnapshots.AnyAsync());
		Assert.False(await db.SnapshotRows.AnyAsync());
	}

	[Fact]
	public async Task SnapshotCompletionPreservesExplanationAndCapsOwnedExpiry()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresJobQueue(db);
		var jobId = await queue.EnqueueAsync(new("analysis", "{}"), default);
		var lease = Assert.IsType<JobLease>(await queue.ClaimAsync(["analysis"], null, "worker", TimeSpan.FromMinutes(1), default));
		var now = DateTime.UtcNow;
		var explanation = new AnalysisExplanationDto("minmax-per-scale", ["source", "scale"], ["limited sources"],
			[new(1, new Dictionary<string, decimal?> { ["ccu"] = null }, new Dictionary<string, IReadOnlyList<string>> { ["popularity"] = ["ccu"] }, ["insufficient_history"])]);
		var snapshot = new AnalysisSnapshotDto(Guid.NewGuid(), "v1", now, now.AddDays(-7), now,
			[new(1, "Game", "developer", null, null, null, null, null, null, null, "insufficient_history", "low")], explanation);
		var inputsExpiry = now.AddDays(2);
		Assert.True(await new PostgresSnapshotStore(db).SaveAndCompleteAsync(jobId, lease.LeaseToken, snapshot, inputsExpiry, "{\"inputs\":[]}", default));
		var result = Assert.IsType<AnalysisSnapshotDto>(await new PostgresSnapshotStore(db).ReadAsync(snapshot.SnapshotId, default));
		Assert.Equal(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(result));
		var parent = await db.AnalysisSnapshots.SingleAsync();
		var child = await db.SnapshotRows.SingleAsync();
		Assert.True(parent.ExpiresAtUtc <= inputsExpiry);
		Assert.Equal(parent.ExpiresAtUtc, child.ExpiresAtUtc);
		Assert.Equal(snapshot.SnapshotId, (await new PostgresJobReader(db).GetAsync(jobId, default))!.ResultId);
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var invalid = new NpgsqlCommand("UPDATE snapshot_rows SET expires_at_utc = expires_at_utc + INTERVAL '1 hour'", connection);
		var error = await Assert.ThrowsAsync<PostgresException>(() => invalid.ExecuteNonQueryAsync());
		Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
	}

	private static GameMetadata Game() => new(1, null, "Game", "developer");
	private static ObservationDto Observation(long id = 1)
	{
		var now = DateTime.UtcNow;
		return new("roblox", id.ToString(), "game", "ccu", 100, "players", now, now, now, now, null, null, "observed", "official", "v1");
	}

	private static Task<int> ExpireLeaseAsync(TrendsDbContext db, Guid jobId) => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE jobs SET lease_until_utc = statement_timestamp() - INTERVAL '1 second' WHERE job_id = {jobId}");
	private static Task<int> AgeAsync(TrendsDbContext db, string table)
	{
		Assert.Contains(table, s_tables);
		var sql = $"UPDATE {table} SET persisted_at_utc = statement_timestamp() - INTERVAL '1104 hours', expires_at_utc = statement_timestamp() - INTERVAL '24 hours'";
		return db.Database.ExecuteSqlRawAsync(sql);
	}

	private sealed class FixedClock(DateTime instant) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(instant);
	}
}


