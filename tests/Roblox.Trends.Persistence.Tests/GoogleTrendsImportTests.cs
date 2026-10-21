using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class GoogleTrendsImportTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task RealCsvImportPersistsImmutableManualBatchAndParentIncarnationsWithoutGenericFacts()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		GameRow first = Game(1, now);
		GameRow second = Game(2, now);
		second.ExpiresAtUtc = now.AddHours(2);
		db.Games.AddRange(first, second);
		await db.SaveChangesAsync();
		GoogleTrendsImportRequestDto request = Request(now, 1, 2);

		GoogleTrendsImportResultDto result = (await Service(db).ImportAsync(request, default)).Value!;

		Assert.True(result.Created);
		Assert.Equal("manual_reported", result.Import.DataQuality);
		Assert.Equal("google_trends", result.Import.SourceId);
		Assert.Equal("google_trends_web_relative_interest_v1", result.Import.MetricDefinition);
		Assert.Equal(second.ExpiresAtUtc, result.Import.ExpiresAtUtc);
		Assert.Equal(first.PersistedAtUtc, result.Import.Series[0].GamePersistedAtUtc);
		Assert.Equal(second.PersistedAtUtc, result.Import.Series[1].GamePersistedAtUtc);
		Assert.All(result.Import.Series, series => Assert.Equal(30, series.Points.Count));
		SearchImportRow row = await db.SearchImports.SingleAsync();
		Assert.Equal(request.CsvText, row.RawCsv);
		Assert.Equal(60, row.PointCount);
		Assert.Equal(2, row.SeriesCount);
		Assert.Equal(result.Import.RawCsvSha256, row.RawCsvSha256);
		Assert.Equal(result.Import.ContextHash, row.ContextHash);
		Assert.Empty(await db.GameObservations.ToArrayAsync());
		Assert.Empty(await db.ExternalObservations.ToArrayAsync());
		Assert.Empty(await db.ExternalEntities.ToArrayAsync());
		Assert.Empty(await db.Classifications.ToArrayAsync());
		GoogleTrendsImportDto read = (await Service(db).GetAsync(request.ImportId, default)).Value!;
		Assert.Equal(result.Import.PersistedAtUtc, read.PersistedAtUtc);
		Assert.Equal(result.Import.Series[0].Points[0], read.Series[0].Points[0]);
		Assert.DoesNotContain("rawCsv\"", JsonSerializer.Serialize(read, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
	}

	[Fact]
	public async Task ReplayKeepsOriginalAuditTimestampsAndPayloadChangesConflict()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.Games.AddRange(Game(1, now), Game(2, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportRequestDto request = Request(now, 1);
		GoogleTrendsImportResultDto created = (await Service(db).ImportAsync(request, default)).Value!;
		db.ChangeTracker.Clear();

		GoogleTrendsImportResultDto replay = (await Service(db).ImportAsync(request, default)).Value!;
		Assert.False(replay.Created);
		Assert.Equal(created.Import.PersistedAtUtc, replay.Import.PersistedAtUtc);
		Assert.Equal(created.Import.ExpiresAtUtc, replay.Import.ExpiresAtUtc);
		var changed = request with { Series = [request.Series[0] with { UniverseId = 2 }] };
		var conflict = await Service(db).ImportAsync(changed, default);
		Assert.Equal(BackendResultKind.Conflict, conflict.Kind);
		Assert.Equal("import_identity_conflict", conflict.ErrorCode);
		Assert.Single(await db.SearchImports.ToArrayAsync());
	}

	[Fact]
	public async Task MissingOrExpiredGameRollsBackWholeBatch()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		Assert.Equal(BackendResultKind.NotFound, (await Service(db).ImportAsync(Request(now, 1, 2), default)).Kind);
		GameRow expired = Game(2, now);
		expired.PersistedAtUtc = now.AddDays(-46);
		expired.ExpiresAtUtc = now.AddDays(-1);
		db.Games.Add(expired);
		await db.SaveChangesAsync();
		Assert.Equal(BackendResultKind.NotFound, (await Service(db).ImportAsync(Request(now, 1, 2), default)).Kind);
		Assert.Empty(await db.SearchImports.IgnoreQueryFilters().ToArrayAsync());
	}

	[Fact]
	public async Task ExpiryIsRecheckedAfterWaitingForGameLock()
	{
		DateTime now = UtcNow();
		await using var seed = fixture.CreateContext();
		GameRow game = Game(1, now);
		game.ExpiresAtUtc = now.AddSeconds(1);
		seed.Games.Add(game);
		await seed.SaveChangesAsync();
		await using var blocker = new NpgsqlConnection(fixture.ConnectionString);
		await blocker.OpenAsync();
		await using var held = await blocker.BeginTransactionAsync();
		await using (var command = new NpgsqlCommand("SELECT universe_id FROM games WHERE universe_id = 1 FOR UPDATE", blocker, held))
		{
			await command.ExecuteScalarAsync();
		}
		await using var importer = fixture.CreateContext(new FixedClock(now));
		Task<BackendResult<GoogleTrendsImportResultDto>> pending = Service(importer, new FixedClock(now)).ImportAsync(Request(now, 1), default);
		await Task.Delay(TimeSpan.FromMilliseconds(1300));
		Assert.False(pending.IsCompleted);
		await held.CommitAsync();

		Assert.Equal(BackendResultKind.NotFound, (await pending).Kind);
		Assert.Empty(await seed.SearchImports.IgnoreQueryFilters().ToArrayAsync());
	}

	[Fact]
	public async Task ConcurrentSameIdentityCreatesExactlyOneBatchAndAllOtherRequestsReplay()
	{
		DateTime now = UtcNow();
		await using var seed = fixture.CreateContext();
		seed.Games.Add(Game(1, now));
		await seed.SaveChangesAsync();
		GoogleTrendsImportRequestDto request = Request(now, 1);

		GoogleTrendsImportResultDto[] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
		{
			await using var db = fixture.CreateContext();
			return (await Service(db).ImportAsync(request, default)).Value!;
		}));

		Assert.Single(results, result => result.Created);
		Assert.Equal(7, results.Count(result => !result.Created));
		Assert.Single(await seed.SearchImports.ToArrayAsync());
		Assert.Single(results.Select(result => result.Import.PersistedAtUtc).Distinct());
	}

	[Fact]
	public async Task ConcurrentIdentityConflictAcrossDifferentParentsRemainsAtomic()
	{
		DateTime now = UtcNow();
		await using var seed = fixture.CreateContext();
		seed.Games.AddRange(Game(1, now), Game(2, now));
		await seed.SaveChangesAsync();
		GoogleTrendsImportRequestDto first = Request(now, 1);
		GoogleTrendsImportRequestDto second = first with { Series = [first.Series[0] with { UniverseId = 2 }] };
		var results = await Task.WhenAll(new[] { first, second }.Select(async request =>
		{
			await using var db = fixture.CreateContext();
			return await Service(db).ImportAsync(request, default);
		}));
		Assert.Single(results, result => result.Kind == BackendResultKind.Success);
		Assert.Single(results, result => result.Kind == BackendResultKind.Conflict);
		Assert.Single(await seed.SearchImports.ToArrayAsync());
	}

	[Fact]
	public async Task ExpiredIdentityCannotBeResurrectedAndReadHidesBoundaryImmediately()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		GoogleTrendsImportRequestDto request = Request(now, 1);
		var parsed = new GoogleTrendsCsvParser().Parse(request, now).Value!;
		SearchImportRow expired = Stored(request.ImportId, now.AddDays(-46), now.AddDays(-1));
		expired.PayloadHash = parsed.PayloadHash;
		db.SearchImports.Add(expired);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();

		Assert.Equal("import_expired", (await Service(db).ImportAsync(request, default)).ErrorCode);
		Assert.Equal(BackendResultKind.NotFound, (await Service(db).GetAsync(request.ImportId, default)).Kind);
		Assert.Empty((await Service(db).ListAsync(new PageQuery(1, 25), default)).Value!.Items);
		Assert.Single(await db.SearchImports.IgnoreQueryFilters().ToArrayAsync());
		await using var before = fixture.CreateContext(new FixedClock(expired.ExpiresAtUtc.AddTicks(-10)));
		Assert.Single(await before.SearchImports.ToArrayAsync());
		await using var at = fixture.CreateContext(new FixedClock(expired.ExpiresAtUtc));
		Assert.Empty(await at.SearchImports.ToArrayAsync());
	}

	[Fact]
	public async Task FutureParentsAndFutureImportRowsAreNotVisibleAsOfReaderClock()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		GameRow game = Game(1, now);
		game.PersistedAtUtc = now.AddHours(1);
		db.Games.Add(game);
		SearchImportRow future = Stored(Guid.NewGuid(), now.AddHours(1), now.AddDays(1));
		db.SearchImports.Add(future);
		await db.SaveChangesAsync();

		Assert.Equal(BackendResultKind.NotFound, (await Service(db).ImportAsync(Request(now, 1), default)).Kind);
		Assert.Equal(BackendResultKind.NotFound, (await Service(db).GetAsync(future.Id, default)).Kind);
		Assert.Equal(0, (await Service(db).ListAsync(new PageQuery(1, 25), default)).Value!.TotalCount);
	}

	[Fact]
	public async Task BatchContentsCannotBeUpdatedThroughEfOrSqlButCleanupDeletesBoundedly()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.SearchImports.AddRange(Enumerable.Range(0, 3).Select(_ => Stored(Guid.NewGuid(), now.AddDays(-46), now.AddDays(-1))));
		await db.SaveChangesAsync();
		SearchImportRow row = await db.SearchImports.IgnoreQueryFilters().FirstAsync();
		row.RawCsv = "changed";
		await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
		db.ChangeTracker.Clear();
		PostgresException error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE search_imports SET raw_csv = 'changed'"));
		Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
		IReadOnlyDictionary<string, int> deleted = await new PostgresRetentionCleanup(db).DeleteExpiredAsync(1, default);
		Assert.Equal(1, deleted.Values.Sum());
		Assert.Equal(1, deleted["search_imports"]);
		Assert.Equal(2, await db.SearchImports.IgnoreQueryFilters().CountAsync());
	}

	[Fact]
	public async Task ListIsStablyPagedAndSummariesExcludeRawCsvAndPoints()
	{
		DateTime now = UtcNow();
		await using var db = fixture.CreateContext();
		db.Games.Add(Game(1, now));
		await db.SaveChangesAsync();
		for (int index = 0; index < 3; index++)
		{
			await Service(db).ImportAsync(Request(now, 1), default);
		}
		var first = (await Service(db).ListAsync(new PageQuery(1, 2), default)).Value!;
		var second = (await Service(db).ListAsync(new PageQuery(2, 2), default)).Value!;
		Assert.Equal(3, first.TotalCount);
		Assert.Equal(2, first.Items.Count);
		Assert.Single(second.Items);
		Assert.Empty(first.Items.Select(row => row.Id).Intersect(second.Items.Select(row => row.Id)));
		Assert.Equal(first.Items.Select(row => row.Id), (await Service(db).ListAsync(new PageQuery(1, 2), default)).Value!.Items.Select(row => row.Id));
		string json = JsonSerializer.Serialize(first, new JsonSerializerOptions(JsonSerializerDefaults.Web));
		Assert.DoesNotContain("csvText", json);
		Assert.DoesNotContain("contentJson", json);
		Assert.DoesNotContain("points", json);
	}

	[Fact]
	public async Task AdditiveUpgradePreservesExistingGamesAndSupportsRollbackThenReapply()
	{
		await using var db = fixture.CreateContext();
		string[] migrations = db.Database.GetMigrations().ToArray();
		IMigrator migrator = db.GetService<IMigrator>();
		try
		{
			await migrator.MigrateAsync(migrations[^2]);
			GameRow game = Game(1, UtcNow());
			// Seed the old schema using its old column set, not the latest EF model with future metadata columns.
			await db.Database.ExecuteSqlInterpolatedAsync($"""
				INSERT INTO games (universe_id,name,developer_name,first_seen_at_utc,persisted_at_utc,expires_at_utc)
				VALUES ({game.UniverseId},{game.Name},{game.DeveloperName},{game.FirstSeenAtUtc},{game.PersistedAtUtc},{game.ExpiresAtUtc})
				""");
			await migrator.MigrateAsync();
			db.ChangeTracker.Clear();
			GameRow actual = await db.Games.SingleAsync();
			Assert.Equal(game.Name, actual.Name);
			Assert.Null(actual.CreatorId);
			Assert.Null(actual.MetadataObservedAtUtc);
			Assert.Null(actual.IconUrl);
			Assert.Empty(await db.SearchImports.ToArrayAsync());
			Assert.True((await Service(db).ImportAsync(Request(UtcNow(), 1), default)).Value!.Created);
			Assert.Empty(await db.Database.GetPendingMigrationsAsync());
		}
		finally
		{
			await migrator.MigrateAsync();
		}
	}

	private static PostgresGoogleTrendsImports Service(TrendsDbContext db, TimeProvider? clock = null) =>
		new(db, new GoogleTrendsCsvParser(), clock ?? TimeProvider.System);

	private static GoogleTrendsImportRequestDto Request(DateTime now, params long[] ids)
	{
		DateTime end = now.Date.AddDays(-1);
		DateTime start = end.AddDays(-30);
		var csv = new StringBuilder("Day," + string.Join(',', ids.Select(id => $"Game {id}")) + "\n");
		for (int day = 0; day < 30; day++)
		{
			csv.Append(start.AddDays(day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
			foreach (long id in ids) { csv.Append(',').Append((day + id) % 101); }
			csv.Append('\n');
		}
		return new(Guid.NewGuid(), csv.ToString(), "https://trends.google.com/trends/explore", now.AddMinutes(-1), "researcher", false,
			new(start, end, "US", "UTC", "web", 0, true),
			ids.Select((id, index) => new GoogleTrendsImportSeriesRequestDto(index + 1, $"Game {id}", id, "search_term", $"Game {id}")).ToArray());
	}

	private static SearchImportRow Stored(Guid id, DateTime persisted, DateTime expiry) => new()
	{
		Id = id, PayloadHash = new string('0', 64), ContextHash = new string('1', 64), RawCsvSha256 = new string('2', 64),
		RawCsv = "Day,test", ContentJson = "{}", SeriesCount = 1, PointCount = 1, PersistedAtUtc = persisted, ExpiresAtUtc = expiry
	};
	private static DateTime UtcNow() => new(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc);
	private static GameRow Game(long id, DateTime now) => new()
	{
		UniverseId = id, Name = $"Game {id}", DeveloperName = "Creator", FirstSeenAtUtc = now.AddDays(-1),
		PersistedAtUtc = now.AddDays(-1), ExpiresAtUtc = now.AddDays(10)
	};
	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now);
	}
}


