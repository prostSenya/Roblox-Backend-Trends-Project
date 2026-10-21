using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Persistence.Entities;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DashboardHistoryPersistenceTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	private static readonly DateTime s_now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);

	public async Task InitializeAsync()
	{
		await fixture.ResetAsync();
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlRawAsync("TRUNCATE dashboard_captures");
	}

	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ConcurrentCaptureHasOneWinnerAndReplayDoesNotChangeFactsOrExpiry()
	{
		var clock = new ManualClock(s_now);
		async Task<DashboardCaptureResult> CaptureAsync()
		{
			await using var context = fixture.CreateContext(clock);
			return await Store(context, clock).CaptureCurrentDayAsync(default);
		}
		var results = await Task.WhenAll(CaptureAsync(), CaptureAsync());
		Assert.Single(results, result => result.Status == "captured");
		Assert.Single(results, result => result.Status == "already_captured");
		await using var db = fixture.CreateContext(clock);
		var first = await db.DashboardCaptures.AsNoTracking().SingleAsync();
		clock.NowUtc = s_now.AddHours(1);
		Assert.Equal("already_captured", (await Store(db, clock).CaptureCurrentDayAsync(default)).Status);
		var replay = await db.DashboardCaptures.AsNoTracking().SingleAsync();
		Assert.Equal(first.ContentJson, replay.ContentJson);
		Assert.Equal(first.PersistedAtUtc, replay.PersistedAtUtc);
		Assert.Equal(first.ExpiresAtUtc, replay.ExpiresAtUtc);
		var report = (await Store(db, clock).ReadAsync(7, default)).Value!;
		Assert.All(report.Days[^1].Capture!.Values, value => Assert.Equal(0, value.Value));
		Assert.Equal(0, await db.Jobs.CountAsync());
		Assert.Equal(0, await db.GameObservations.CountAsync());
		var tracked = await db.DashboardCaptures.SingleAsync();
		tracked.ContentJson = "{}";
		await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
	}

	[Fact]
	public async Task FailedCaptureRollsBackAndRestartCapturesOnlyCurrentDay()
	{
		var clock = new ManualClock(s_now.Date.AddMinutes(4));
		await using var db = fixture.CreateContext(clock);
		Assert.Equal("before_capture_time", (await Store(db, clock).CaptureCurrentDayAsync(default)).Reason);
		Assert.Equal(0, await db.DashboardCaptures.CountAsync());
		clock.NowUtc = s_now;
		var failing = new PostgresDashboardHistory(db, new FailingCatalog(), Monitoring(db, clock), clock);
		await Assert.ThrowsAsync<IOException>(() => failing.CaptureCurrentDayAsync(default));
		Assert.Equal(0, await db.DashboardCaptures.CountAsync());
		Assert.Equal("captured", (await Store(db, clock).CaptureCurrentDayAsync(default)).Status);
		clock.NowUtc = s_now.AddDays(3);
		Assert.Equal("captured", (await Store(db, clock).CaptureCurrentDayAsync(default)).Status);
		var report = (await Store(db, clock).ReadAsync(7, default)).Value!;
		Assert.Equal(2, report.Days.Count(day => day.Status == "captured"));
		Assert.Equal("not_captured", report.Days[^2].Status);
		Assert.Equal("not_captured", report.Days[^3].Status);
		Assert.All(report.Days[^1].Changes, change => Assert.Contains("previous_day_not_captured", change.Reasons));
		Assert.Equal(2, await db.DashboardCaptures.CountAsync());
		Assert.Equal(0, await db.Jobs.CountAsync());
	}

	[Fact]
	public async Task BoundedReadChoosesLatestPolicyPerDayAndHidesExactExpiryBeforeCleanup()
	{
		var clock = new ManualClock(s_now);
		await using var db = fixture.CreateContext(clock);
		var current = Capture(s_now.Date, 5);
		var previous = Capture(s_now.Date.AddDays(-1), 2);
		db.DashboardCaptures.AddRange(Row(current), Row(previous), Row(current with
		{
			PolicyVersion = "newer-capture-policy",
			StartedAtUtc = current.StartedAtUtc.AddMinutes(1), CompletedAtUtc = current.CompletedAtUtc.AddMinutes(1),
			Values = current.Values.Select(value => value with { Value = 9, AsOfUtc = value.AsOfUtc.AddMinutes(1) }).ToArray()
		}));
		var expiring = Row(Capture(s_now.Date.AddDays(-2), 1));
		expiring.ExpiresAtUtc = s_now.AddSeconds(1);
		db.DashboardCaptures.Add(expiring);
		await db.SaveChangesAsync();
		db.ChangeTracker.Clear();
		var store = Store(db, clock);
		var first = (await store.ReadAsync(7, default)).Value!;
		Assert.Equal(7, first.Days.Count);
		Assert.Equal(9, first.Days[^1].Capture!.Values[0].Value);
		Assert.Contains("scope_or_policy_changed", first.Days[^1].Changes[0].Reasons);
		Assert.Equal("captured", first.Days[^3].Status);
		Assert.Empty(db.ChangeTracker.Entries());
		clock.NowUtc = s_now.AddSeconds(1);
		var atExpiry = (await store.ReadAsync(7, default)).Value!;
		Assert.Equal("not_captured", atExpiry.Days[^3].Status);
		Assert.Equal(4, await db.DashboardCaptures.IgnoreQueryFilters().CountAsync());
		Assert.Equal(BackendResultKind.Invalid, (await store.ReadAsync(45, default)).Kind);
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.ReadAsync(7, new CancellationToken(true)));
		Assert.Equal(0, await db.Jobs.CountAsync());
	}

	[Fact]
	public async Task CleanupRemovesExpiredDailyFactsUsingActualDatabaseClock()
	{
		await using var db = fixture.CreateContext();
		var expired = Row(Capture(DateTime.UtcNow.Date.AddDays(-46), 1));
		db.DashboardCaptures.Add(expired);
		await db.SaveChangesAsync();
		var cleanup = await new PostgresRetentionCleanup(db).DeleteExpiredAsync(100, default);
		Assert.Equal(1, cleanup["dashboard_captures"]);
		Assert.Equal(0, await db.DashboardCaptures.IgnoreQueryFilters().CountAsync());
	}

	private static PostgresDashboardHistory Store(TrendsDbContext db, TimeProvider clock) =>
		new(db, new PostgresDiscoveryCatalog(db), Monitoring(db, clock), clock);

	private static PostgresCandidateMonitoring Monitoring(TrendsDbContext db, TimeProvider clock) =>
		new(db, new PostgresJobQueue(db), clock, new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));

	private static DashboardCaptureDto Capture(DateTime day, long value)
	{
		DateTime at = day.AddHours(1);
		return new(day, at, at, DashboardHistoryPolicy.Version, DashboardHistoryPolicy.Keys.Select(key =>
			new DashboardKpiValueDto(key, value, "count", "fixture-scope", "fixture-policy", at, [])).ToArray());
	}

	private static DashboardCaptureRow Row(DashboardCaptureDto capture) => new()
	{
		DayUtc = capture.DayUtc, StartedAtUtc = capture.StartedAtUtc, CompletedAtUtc = capture.CompletedAtUtc,
		PolicyVersion = capture.PolicyVersion, ContentJson = JsonSerializer.Serialize(capture),
		PersistedAtUtc = capture.CompletedAtUtc, ExpiresAtUtc = capture.CompletedAtUtc.AddDays(45)
	};

	private sealed class ManualClock(DateTime now) : TimeProvider
	{
		public DateTime NowUtc { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(NowUtc);
	}

	private sealed class FailingCatalog : IDiscoveryCatalog
	{
		public Task<DiscoveryCatalogCounts> CountAsync(DateTime fromUtc, DateTime untilUtc, CancellationToken cancellationToken) =>
			throw new IOException("Synthetic DB reader failure before capture commit.");
		public Task<int> IngestAsync(IReadOnlyList<DiscoveryOrigin> origins, DateTime? sourceExpiresAtUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<int> ImportRetainedChartsAsync(int maximumRuns, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<IReadOnlyList<DiscoveryCandidate>> ListCandidatesAsync(int limit, long? afterUniverseId, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<IReadOnlyList<DiscoveryOrigin>> GetOriginsAsync(long universeId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
