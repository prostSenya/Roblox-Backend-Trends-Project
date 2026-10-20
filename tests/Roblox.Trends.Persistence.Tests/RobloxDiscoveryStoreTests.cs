using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class RobloxDiscoveryStoreTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task CompletionIsAtomicImmutableAndDoesNotEnrollGamesOrRenewRetention()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		var result = Assert.IsType<RobloxDiscoveryRunDto>(await store.ReadAsync(lease.JobId, default));
		Assert.Equal(new long[] { 1, 2 }, result.UniverseIds);
		Assert.Equal(2, result.Charts.Count);
		var job = await db.Jobs.AsNoTracking().SingleAsync();
		Assert.Equal("completed", job.Status);
		Assert.Equal(lease.JobId, job.ResultId);
		Assert.True(result.ExpiresAtUtc <= job.ExpiresAtUtc);
		Assert.False(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		Assert.Equal(result.ExpiresAtUtc, (await store.ReadAsync(lease.JobId, default))!.ExpiresAtUtc);
		Assert.False(await db.Games.AnyAsync());
		Assert.False(await db.GameObservations.AnyAsync());
		var row = await db.RobloxDiscoveryRuns.SingleAsync();
		row.Status = "partial";
		await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
		await using var connection = new NpgsqlConnection(fixture.ConnectionString);
		await connection.OpenAsync();
		await using var update = new NpgsqlCommand("UPDATE roblox_discovery_runs SET status = 'partial'", connection);
		Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => update.ExecuteNonQueryAsync())).SqlState);
	}

	[Theory]
	[InlineData("collect", "roblox")]
	[InlineData("roblox_discovery", "youtube")]
	public async Task WrongJobKindOrSourceCannotWriteOrComplete(string type, string source)
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db, type, source);
		Assert.False(await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		Assert.False(await db.RobloxDiscoveryRuns.AnyAsync());
		Assert.Equal("running", (await db.Jobs.AsNoTracking().SingleAsync()).Status);
	}

	[Theory]
	[InlineData("token")]
	[InlineData("lease")]
	[InlineData("job")]
	public async Task StaleOwnershipOrExpiredJobWritesNothing(string kind)
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		if (kind == "lease")
		{
			await db.Database.ExecuteSqlRawAsync("UPDATE jobs SET lease_until_utc = clock_timestamp() - INTERVAL '1 second'");
		}
		if (kind == "job")
		{
			await db.Database.ExecuteSqlRawAsync("UPDATE jobs SET persisted_at_utc = clock_timestamp() - INTERVAL '46 days', expires_at_utc = clock_timestamp() - INTERVAL '2 days'");
		}
		Assert.False(await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId,
			kind == "token" ? Guid.NewGuid() : lease.LeaseToken, Run(lease.JobId), default));
		Assert.False(await db.RobloxDiscoveryRuns.IgnoreQueryFilters().AnyAsync());
	}

	[Theory]
	[InlineData("identity")]
	[InlineData("utc")]
	[InlineData("union")]
	[InlineData("context")]
	[InlineData("absence")]
	[InlineData("size")]
	[InlineData("filters")]
	[InlineData("status")]
	[InlineData("position")]
	public async Task InvalidRunIsRejectedBeforeAnyWrite(string kind)
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		var run = Run(lease.JobId);
		run = kind switch
		{
			"identity" => run with { Id = Guid.NewGuid() },
			"utc" => run with { StartedAtUtc = DateTime.SpecifyKind(run.StartedAtUtc, DateTimeKind.Unspecified) },
			"union" => run with { UniverseIds = [1] },
			"context" => run with { Country = "US" },
			"absence" => run with { Charts = [run.Charts[0] with { CanConfirmAbsence = true }, run.Charts[1]] },
			"filters" => run with { Charts = [run.Charts[0] with { AppliedFilters = "country=US,device=all" }, run.Charts[1]] },
			"status" => run with { Status = "partial" },
			"position" => run with { Charts = [run.Charts[0], run.Charts[1] with { Games = [run.Charts[1].Games[0], run.Charts[1].Games[1] with { Position = 1 }] }] },
			_ => run with { Charts = [run.Charts[0] with { Games = Enumerable.Range(1, 1001).Select(index => new RobloxDiscoveryGameDto(index, null, index, "game", null, null, null, null, null)).ToArray() }, run.Charts[1]] }
		};
		await Assert.ThrowsAsync<ArgumentException>(() => new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		Assert.False(await db.RobloxDiscoveryRuns.AnyAsync());
		Assert.Equal("running", (await db.Jobs.AsNoTracking().SingleAsync()).Status);
	}

	[Fact]
	public async Task LargeValidDiscoveryRunExceedingOldTwoMiBBoundRoundTrips()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		RobloxDiscoveryRunDto baseline = Run(lease.JobId);
		var charts = baseline.Charts.Select((chart, index) => chart with
		{
			Games = Enumerable.Range(1 + index * 1000, 1000)
				.Select(position => new RobloxDiscoveryGameDto(position, position + 10000,
					position - index * 1000, new string('N', 512), 10, 8, 1, new string('G', 512), false))
				.ToArray()
		}).ToArray();
		var run = baseline with { Charts = charts, UniverseIds = Enumerable.Range(1, 2000).Select(id => (long)id).ToArray() };
		Assert.True(System.Text.Encoding.UTF8.GetByteCount(System.Text.Json.JsonSerializer.Serialize(run)) > 2 * 1024 * 1024);
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		var restored = Assert.IsType<RobloxDiscoveryRunDto>(await store.ReadAsync(lease.JobId, default));
		Assert.Equal(2000, restored.UniverseIds.Count);
		Assert.All(restored.Charts, chart => Assert.Equal(1000, chart.Games.Count));
	}

	[Fact]
	public async Task ExpiryBoundaryHidesRunAndSummaryAndBoundedCleanupDeletesIt()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		var row = await db.RobloxDiscoveryRuns.AsNoTracking().SingleAsync();
		await using var boundary = fixture.CreateContext(new FixedClock(row.ExpiresAtUtc));
		Assert.Null(await new PostgresRobloxDiscoveryRunStore(boundary).ReadAsync(row.Id, default));
		Assert.Empty((await new PostgresRobloxDiscoveryRunStore(boundary).ListAsync(new(), default)).Items);
		Assert.False(await boundary.RobloxDiscoveryRuns.AnyAsync());
		// Immutable expired rows can be seeded directly; cleanup must not UPDATE immutable results.
		db.RobloxDiscoveryRuns.Add(new RobloxDiscoveryRunRow { Id = Guid.NewGuid(), Status = "unavailable", StartedAtUtc = DateTime.UtcNow.AddDays(-46), CompletedAtUtc = DateTime.UtcNow.AddDays(-46), ContentJson = "{}", PersistedAtUtc = DateTime.UtcNow.AddDays(-46), ExpiresAtUtc = DateTime.UtcNow.AddDays(-2) });
		await db.SaveChangesAsync();
		Assert.Equal(1, (await new PostgresRetentionCleanup(db).DeleteExpiredAsync(1, default))["roblox_discovery_runs"]);
		Assert.Single(await db.RobloxDiscoveryRuns.IgnoreQueryFilters().ToArrayAsync());
	}

	[Fact]
	public async Task SummariesArePagedDeterministicallyAndSkipJsonDeserialization()
	{
		await using var db = fixture.CreateContext();
		for (int index = 0; index < 3; index++)
		{
			var lease = await LeaseAsync(db);
			Assert.True(await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		}
		var store = new PostgresRobloxDiscoveryRunStore(db);
		var first = await store.ListAsync(new(1, 2), default);
		var second = await store.ListAsync(new(2, 2), default);
		Assert.Equal(3, first.TotalCount);
		Assert.Equal(2, first.Items.Count);
		Assert.Single(second.Items);
		Assert.Equal(3, first.Items.Concat(second.Items).Select(item => item.Id).Distinct().Count());
		Assert.All(first.Items, item => Assert.Equal(2, item.UniqueGameCount));
		await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ListAsync(new(0, 1), default));
	}

	[Fact]
	public async Task ResultExpiryIsCappedByShortLivedJobAndCorruptPayloadIsNotReturned()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		await db.Database.ExecuteSqlRawAsync("UPDATE jobs SET persisted_at_utc = clock_timestamp() - INTERVAL '44 days', expires_at_utc = clock_timestamp() + INTERVAL '1 hour'");
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, Run(lease.JobId), default));
		var job = await db.Jobs.AsNoTracking().SingleAsync();
		Assert.Equal(job.ExpiresAtUtc, (await store.ReadAsync(lease.JobId, default))!.ExpiresAtUtc);
		var corruptId = Guid.NewGuid();
		db.RobloxDiscoveryRuns.Add(new RobloxDiscoveryRunRow { Id = corruptId, Status = "unavailable", StartedAtUtc = DateTime.UtcNow, CompletedAtUtc = DateTime.UtcNow, ContentJson = "{}" });
		await db.SaveChangesAsync();
		Assert.Null(await store.ReadAsync(corruptId, default));
	}

	[Fact]
	public async Task EmptyPartialContinuationCanBeStoredAsUnavailableRun()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		var run = Run(lease.JobId);
		run = run with { Status = "unavailable", UniverseIds = [], Charts = run.Charts.Select(chart => chart with
			{ Status = "partial", Coverage = "bounded_partial", ReasonCode = "continuation_not_supported", ContinuationToken = "next", Games = [] }).ToArray() };
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		Assert.Equal("unavailable", (await store.ReadAsync(lease.JobId, default))!.Status);
		Assert.Equal("completed", (await db.Jobs.AsNoTracking().SingleAsync()).Status);
	}

	[Fact]
	public async Task SubmicrosecondEvidenceRoundTripsWithoutRejectingPostgresTimestampPrecision()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db);
		var run = Run(lease.JobId);
		DateTime completed = new(run.CompletedAtUtc.AddSeconds(-1).Ticks / 10 * 10 + 7, DateTimeKind.Utc);
		run = run with { StartedAtUtc = completed.AddSeconds(-1), CompletedAtUtc = completed,
			Charts = run.Charts.Select(chart => chart with { FetchedAtUtc = completed }).ToArray() };
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		var result = Assert.IsType<RobloxDiscoveryRunDto>(await store.ReadAsync(lease.JobId, default));
		Assert.Equal(7, result.CompletedAtUtc.Ticks % 10);
		Assert.Equal(run.StartedAtUtc, result.StartedAtUtc);
		Assert.Equal(run.CompletedAtUtc, result.CompletedAtUtc);
		var row = await db.RobloxDiscoveryRuns.AsNoTracking().SingleAsync();
		Assert.Equal(0, row.CompletedAtUtc.Ticks % 10);
		Assert.Equal(DateTimeKind.Utc, row.StartedAtUtc.Kind);
		Assert.Equal(DateTimeKind.Utc, row.CompletedAtUtc.Kind);
	}

	[Fact]
	public async Task ConcurrentCompletionCommitsExactlyOneRunForTheLease()
	{
		await using var seed = fixture.CreateContext();
		var lease = await LeaseAsync(seed);
		var run = Run(lease.JobId);
		Task<bool>[] attempts = Enumerable.Range(0, 2).Select(async _ =>
		{
			await using var db = fixture.CreateContext();
			return await new PostgresRobloxDiscoveryRunStore(db).SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default);
		}).ToArray();
		bool[] results = await Task.WhenAll(attempts);
		Assert.Single(results, result => result);
		Assert.Single(results, result => result == false);
		Assert.Single(await seed.RobloxDiscoveryRuns.AsNoTracking().ToArrayAsync());
		var job = await seed.Jobs.AsNoTracking().SingleAsync();
		Assert.Equal("completed", job.Status);
		Assert.Equal(lease.JobId, job.ResultId);
	}

	[Fact]
	public async Task DiscoveryMigrationCanBeRemovedAndReappliedWithoutChangingExistingGames()
	{
		await using var db = fixture.CreateContext();
		db.Games.Add(new GameRow { UniverseId = 91, Name = "Preserved", DeveloperName = "Developer", FirstSeenAtUtc = DateTime.UtcNow });
		await db.SaveChangesAsync();
		string[] migrations = db.Database.GetMigrations().ToArray();
		Assert.Contains("20261019140000_DiscoveryRetainedCatalog", migrations);
		var migrator = db.GetService<IMigrator>();
		await migrator.MigrateAsync("20261017212958_GoogleTrendsManualImports");
		Assert.Equal("Preserved", await db.Games.AsNoTracking().Select(game => game.Name).SingleAsync());
		await using (var connection = new NpgsqlConnection(fixture.ConnectionString))
		{
			await connection.OpenAsync();
			await using var table = new NpgsqlCommand("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'", connection);
			Assert.Equal(11L, await table.ExecuteScalarAsync());
		}
		await migrator.MigrateAsync();
		await migrator.MigrateAsync();
		Assert.Empty(await db.Database.GetPendingMigrationsAsync());
		Assert.Equal("Preserved", await db.Games.AsNoTracking().Select(game => game.Name).SingleAsync());
		Assert.Empty(await db.RobloxDiscoveryRuns.AsNoTracking().ToArrayAsync());
	}


	[Fact]
	public async Task GenreRunPersists16MembershipSlicesAlongsideLegacyRows()
	{
		await using var db = fixture.CreateContext();
		var oldLease = await LeaseAsync(db);
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(oldLease.JobId, oldLease.LeaseToken, Run(oldLease.JobId), default));
		var lease = await LeaseAsync(db, "roblox_genre_discovery");
		DateTime start = DateTime.UtcNow.AddSeconds(-1);
		DateTime now = DateTime.UtcNow;
		var sorts = Roblox.Trends.Application.Discovery.RobloxGenreCatalog.Sorts;
		var charts = sorts.Select((sort, i) => new RobloxDiscoveryChartDto(sort.SortId, sort.DisplayName,
			"available", "returned_slice_no_pagination", null, "country=all,device=all,age=all", now,
			$"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId={sort.SortId}", 1, null, false,
			[new RobloxDiscoveryGameDto(i == 15 ? 99 : 1, i + 100, 1, "Sample", 10, null, null, "RPG", false)],
			sort.Kind, sort.Genre)).ToArray();
		var audit = new RobloxDiscoveryCatalogAuditDto("complete", null, now, 2, 16, sorts.Select(sort => sort.SortId).ToArray());
		var run = new RobloxDiscoveryRunDto(lease.JobId, "roblox", "roblox-charts-v1.1", "all", "all", start, now,
			"completed", charts, [1, 99], null, null, 2, Roblox.Trends.Application.Discovery.RobloxGenreCatalog.Version, audit);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		var result = Assert.IsType<RobloxDiscoveryRunDto>(await store.ReadAsync(lease.JobId, default));
		Assert.Equal(16, result.Charts.Count);
		Assert.Equal(new long[] { 1, 99 }, result.UniverseIds);
		Assert.Equal(2, result.PlanVersion);
		Assert.NotNull(await store.ReadAsync(oldLease.JobId, default));
		var catalog = new PostgresDiscoveryCatalog(db);
		var retained = await catalog.ListCandidatesAsync(20, null, default);
		Assert.Equal(3, retained.Count); // 1/2 from legacy, 1/99 from genre.
		Assert.Equal(17, retained.Single(candidate => candidate.UniverseId == 1).OriginCount); // 2 legacy + 15 genre.
		Assert.False(await db.Games.AnyAsync());
	}

	[Fact]
	public async Task PartialGenreCatalogAt256SortLimitCanBePersistedBut257IsRejected()
	{
		await using var db = fixture.CreateContext();
		var lease = await LeaseAsync(db, "roblox_genre_discovery");
		DateTime now = DateTime.UtcNow;
		var sorts = Roblox.Trends.Application.Discovery.RobloxGenreCatalog.Sorts;
		var charts = sorts.Select(sort => new RobloxDiscoveryChartDto(sort.SortId, sort.DisplayName,
			"available", "returned_slice_no_pagination", null, "country=all,device=all", now,
			$"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId={sort.SortId}", 1, null, false, [],
			sort.Kind, sort.Genre)).ToArray();
		var audit = new RobloxDiscoveryCatalogAuditDto("partial", "catalog_sort_limit_reached", now, 1, 256,
			sorts.Select(sort => sort.SortId).ToArray());
		var run = new RobloxDiscoveryRunDto(lease.JobId, "roblox", "roblox-charts-v1.1", "all", "all",
			now.AddSeconds(-1), now, "partial", charts, [], null, null, 2,
			Roblox.Trends.Application.Discovery.RobloxGenreCatalog.Version, audit);
		var store = new PostgresRobloxDiscoveryRunStore(db);
		Assert.True(await store.SaveAndCompleteAsync(lease.JobId, lease.LeaseToken, run, default));
		var persisted = Assert.IsType<RobloxDiscoveryRunDto>(await store.ReadAsync(lease.JobId, default));
		Assert.Equal(256, persisted.CatalogAudit!.SortsObserved);
		Assert.Equal("catalog_sort_limit_reached", persisted.CatalogAudit.ReasonCode);
		Assert.Equal("partial", persisted.Status);

		var overflowingLease = await LeaseAsync(db, "roblox_genre_discovery");
		var overflowing = run with { Id = overflowingLease.JobId, CatalogAudit = audit with { SortsObserved = 257 } };
		await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAndCompleteAsync(
			overflowingLease.JobId, overflowingLease.LeaseToken, overflowing, default));
		Assert.Null(await store.ReadAsync(overflowingLease.JobId, default));
	}

	private static async Task<JobLease> LeaseAsync(TrendsDbContext db, string type = "roblox_discovery", string source = "roblox")
	{
		var queue = new PostgresJobQueue(db);
		await queue.EnqueueAsync(new(type, "{}", source), default);
		return Assert.IsType<JobLease>(await queue.ClaimAsync([type], source, "discovery-test", TimeSpan.FromMinutes(1), default));
	}

	private static RobloxDiscoveryRunDto Run(Guid id)
	{
		DateTime now = DateTime.UtcNow;
		return new(id, "roblox", "roblox-charts-v1.0", "all", "all", now.AddSeconds(-1), now, "completed",
			[new("top-trending", "Trending", "available", "returned_slice_no_pagination", null, "country=all,device=all", now,
				"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId=top-trending", 1, null, false,
				[new(1, 11, 1, "First", 12, 8, 1, null, false)]),
			new("up-and-coming", "Up and Coming", "available", "returned_slice_no_pagination", null, "country=all,device=all", now,
				"https://apis.roblox.com/explore-api/v1/get-sort-content?sortId=up-and-coming", 1, null, false,
				[new(1, 11, 1, "First", 12, 8, 1, null, false), new(2, 22, 2, "Second", 2, null, null, null, false)])], [1, 2]);
	}

	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}





