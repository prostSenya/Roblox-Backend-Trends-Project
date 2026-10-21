using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Analysis;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;
using Xunit.Abstractions;

namespace Roblox.Trends.Persistence.Tests;

public sealed class ProductRankingsPersistenceTests(PostgresFixture fixture, ITestOutputHelper output)
	: IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly DateTime s_atUtc = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task PostgreSqlSnapshotReadExcludesExactExpiryBeforeRankingAndKeepsHistoricalContext()
	{
		var clock = new ManualClock(s_atUtc);
		await using var db = fixture.CreateContext(clock);
		AnalysisSnapshotDto snapshot = Snapshot(3);
		db.AnalysisSnapshots.Add(Row(snapshot, s_atUtc.AddSeconds(2)));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var reader = new SnapshotProductRankingsReader(new PostgresAnalysisJobs(new PostgresJobQueue(db),
			new PostgresJobReader(db), new PostgresSnapshotStore(db)));
		var first = await reader.ReadGamesAsync(snapshot.SnapshotId, new(new PageQuery()), default);
		Assert.Equal(BackendResultKind.Success, first.Kind);
		Assert.Equal(snapshot.PeriodStartUtc, first.Value!.Context.PeriodStartUtc);
		Assert.Equal(snapshot.AlgorithmVersion, first.Value.Context.AlgorithmVersion);
		Assert.Equal(3, first.Value.Games.TotalCount);
		Assert.All(first.Value.Games.Items, game => Assert.Null(game.OpportunityScore));
		clock.NowUtc = s_atUtc.AddSeconds(2);
		var expired = await reader.ReadGamesAsync(snapshot.SnapshotId, new(new PageQuery()), default);
		Assert.Equal(BackendResultKind.NotFound, expired.Kind);
		Assert.Null(expired.Value);
	}

	[Fact]
	public async Task FiveHundredGameStoredSnapshotIsBoundedAndReadDoesNotCreateJobs()
	{
		await using var db = fixture.CreateContext(new ManualClock(s_atUtc));
		AnalysisSnapshotDto snapshot = Snapshot(500);
		db.AnalysisSnapshots.Add(Row(snapshot, s_atUtc.AddDays(1)));
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var reader = new SnapshotProductRankingsReader(new PostgresAnalysisJobs(new PostgresJobQueue(db),
			new PostgresJobReader(db), new PostgresSnapshotStore(db)));
		var watch = Stopwatch.StartNew();
		var result = await reader.ReadGamesAsync(snapshot.SnapshotId, new(new PageQuery(2, 100)), default);
		watch.Stop();
		Assert.Equal(BackendResultKind.Success, result.Kind);
		Assert.Equal(500, result.Value!.Context.CohortGames);
		Assert.Equal(500, result.Value.Games.TotalCount);
		Assert.Equal(100, result.Value.Games.Items.Count);
		Assert.Empty(db.ChangeTracker.Entries());
		Assert.Equal(0, await db.Jobs.CountAsync());
		Assert.Equal(0, await db.ExportJobs.CountAsync());
		output.WriteLine($"Stored bounded500 snapshot bytes={JsonSerializer.SerializeToUtf8Bytes(snapshot).Length}; read+decode+ranking={watch.Elapsed.TotalMilliseconds:0.###}ms; page100; no cache/provider/jobs.");
	}

	private static AnalysisSnapshotDto Snapshot(int count)
	{
		var games = Enumerable.Range(1, count).Select(id => new GameListItemDto(id, "retained-snapshot-game-" + id,
			"captured creator", null, null, null, null, null, null, null, "insufficient_history", "low")).ToArray();
		var request = new AnalysisJobRequestDto("7d", ["roblox"], [], [], new([], null, null), "normal");
		return AnalysisSnapshotBuilder.Build(Guid.NewGuid(), new(request, s_atUtc, s_atUtc.AddDays(-7), s_atUtc,
			s_atUtc.AddDays(1), games, []));
	}

	private static AnalysisSnapshotRow Row(AnalysisSnapshotDto snapshot, DateTime expiresAtUtc) => new()
	{
		SnapshotId = snapshot.SnapshotId, AlgorithmVersion = snapshot.AlgorithmVersion, CreatedAtUtc = snapshot.CreatedAtUtc,
		PeriodStartUtc = snapshot.PeriodStartUtc, PeriodEndUtc = snapshot.PeriodEndUtc,
		GamesJson = JsonSerializer.Serialize(snapshot), InputsJson = "{}", PersistedAtUtc = s_atUtc, ExpiresAtUtc = expiresAtUtc
	};

	private sealed class ManualClock(DateTime nowUtc) : TimeProvider
	{
		public DateTime NowUtc { get; set; } = nowUtc;
		public override DateTimeOffset GetUtcNow() => new(NowUtc);
	}
}
