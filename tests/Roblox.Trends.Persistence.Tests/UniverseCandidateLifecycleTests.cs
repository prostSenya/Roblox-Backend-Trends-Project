using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class UniverseCandidateLifecycleTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task RegistrationIsIdempotentAndDoesNotRenewOrRestartAnExcludedCampaign()
	{
		await using var db = fixture.CreateContext();
		var registry = new PostgresUniverseCandidateRegistry(db, TimeProvider.System);
		await registry.RegisterAsync([1], default);
		DateTime persisted = await ScalarAsync<DateTime>(db, "SELECT persisted_at_utc FROM universe_scan_candidates WHERE universe_id=1");
		DateTime expiry = await ScalarAsync<DateTime>(db, "SELECT expires_at_utc FROM universe_scan_candidates WHERE universe_id=1");
		Assert.Equal(TimeSpan.FromDays(45), expiry - persisted);
		await db.Database.ExecuteSqlRawAsync("UPDATE universe_scan_candidates SET status='excluded', reason='test' WHERE universe_id=1");
		await registry.RegisterAsync([1, 1], default);
		Assert.Equal(persisted, await ScalarAsync<DateTime>(db, "SELECT persisted_at_utc FROM universe_scan_candidates WHERE universe_id=1"));
		Assert.Equal(expiry, await ScalarAsync<DateTime>(db, "SELECT expires_at_utc FROM universe_scan_candidates WHERE universe_id=1"));
		Assert.Equal("excluded", await ScalarAsync<string>(db, "SELECT status FROM universe_scan_candidates WHERE universe_id=1"));
		await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Database.ExecuteSqlRawAsync(
			"UPDATE universe_scan_candidates SET expires_at_utc=expires_at_utc+INTERVAL '1 second' WHERE universe_id=1"));
	}

	[Fact]
	public async Task ConfirmedZeroStopsBothSchedulersAndIndependentDiscoveryCanReturnTheGame()
	{
		DateTime now = DateTime.UtcNow;
		await using var db = fixture.CreateContext();
		await SeedCampaignAsync(db, 1, now.AddDays(-7));
		await SaveSamplesAsync(db, 1, now, 7, 0, 0);
		var outcome = await new PostgresUniverseCandidateRegistry(db, new FixedClock(now)).RunOnceAsync(default);
		Assert.Equal(1, outcome.Excluded);
		var queue = new PostgresJobQueue(db);
		Assert.Equal(0, (await new PostgresCatalogStatisticsScheduler(db, queue, new FixedClock(now))
			.RunOnceAsync(false, true, default)).ScheduledBatches);
		Assert.Equal(0, (await CandidateScheduler(db, now).RunOnceAsync(default)).DueCandidates);
		Assert.False((await CandidateScheduler(db, now).GetGameStatusAsync(1, true, default)).Eligible);
		Assert.Equal("seven_days_confirmed_zero_activity",
			(await CandidateScheduler(db, now).GetGameStatusAsync(1, true, default)).Reason);

		await new PostgresDiscoveryCatalog(db).IngestAsync([Origin(1, now)], null, default);
		Assert.True((await CandidateScheduler(db, now).GetGameStatusAsync(1, true, default)).Eligible);
		Assert.Equal(1, (await CandidateScheduler(db, now).RunOnceAsync(default)).DueCandidates);
	}

	[Fact]
	public async Task ZeroProbationBypassesReserveAndRegistryAloneIsEnoughForScheduling()
	{
		DateTime now = DateTime.UtcNow;
		await using var db = fixture.CreateContext();
		await SeedCampaignAsync(db, 1, now.AddDays(-1));
		DateTime prior = now.AddMinutes(-1);
		await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO candidate_monitor_snapshots
			    (id, universe_id, mode, reason, qualification_status, qualification_policy_version,
			    mode_since_utc, persisted_at_utc, next_due_at_utc, expires_at_utc)
			VALUES ({Guid.NewGuid()}, 1, 'reserve', 'test', 'undetermined', 'test',
			    {prior}, {prior}, {now.AddHours(24)}, {prior.AddDays(45)})
			""");
		var candidate = await CandidateScheduler(db, now).RunOnceAsync(default);
		Assert.Equal(1, candidate.Scheduled);
		Assert.Equal("active", await ScalarAsync<string>(db,
			"SELECT mode FROM candidate_monitor_snapshots ORDER BY persisted_at_utc DESC, id DESC LIMIT 1"));
		Assert.Equal(1, (await new PostgresCatalogStatisticsScheduler(db, new PostgresJobQueue(db), new FixedClock(now))
			.RunOnceAsync(false, true, default)).ScheduledBatches);
	}

	[Fact]
	public async Task ThirtyDayCutoffStopsSchedulingBeforeEvaluationWithoutStoppingPromotedOrIndependentGames()
	{
		DateTime now = DateTime.UtcNow;
		await using var db = fixture.CreateContext();
		for (int id = 1; id <= 4; id++)
		{
			await SeedCampaignAsync(db, id, now.AddDays(-31));
		}
		await new PostgresDiscoveryCatalog(db).IngestAsync(Enumerable.Range(1, 4)
			.Select(id => Origin(id, now, "roblox_universe_scan")).ToArray(), null, default);
		await db.Database.ExecuteSqlRawAsync("UPDATE universe_scan_candidates SET status='promoted' WHERE universe_id=2");
		await new PostgresDiscoveryCatalog(db).IngestAsync([Origin(4, now)], null, default);
		await db.Database.ExecuteSqlInterpolatedAsync($"""
			INSERT INTO roblox_chart_tracking_snapshots
			    (id, universe_id, last_top_seen_at_utc, first_tracked_at_utc, persisted_at_utc, expires_at_utc)
			VALUES ({Guid.NewGuid()}, 3, {now}, {now}, {now}, {now.AddDays(45)})
			""");

		var scheduler = CandidateScheduler(db, now);
		var expired = await scheduler.GetGameStatusAsync(1, true, default);
		Assert.False(expired.Eligible);
		Assert.Equal("trial_expired_pending_evaluation", expired.Reason);
		Assert.Equal("probation", await ScalarAsync<string>(db,
			"SELECT status FROM universe_scan_candidates WHERE universe_id=1"));
		var candidates = await scheduler.RunOnceAsync(default);
		Assert.Equal(3, candidates.DueCandidates);
		Assert.Equal(2, candidates.Scheduled);
		Assert.Equal(1, candidates.ChartsOwned);
		var statistics = await new PostgresCatalogStatisticsScheduler(db, new PostgresJobQueue(db), new FixedClock(now))
			.RunOnceAsync(true, true, default);
		Assert.Equal(3, statistics.ConsideredGames);
	}

	[Fact]
	public async Task CampaignExpiryDistinguishesMissingHistoryAndPromotionSurvivesFurtherEvaluation()
	{
		DateTime now = DateTime.UtcNow;
		await using var db = fixture.CreateContext();
		await SeedCampaignAsync(db, 1, now.AddDays(-30));
		await SeedCampaignAsync(db, 2, now.AddDays(-2));
		await SaveSamplesAsync(db, 2, now, 2, 26, 0);
		var registry = new PostgresUniverseCandidateRegistry(db, new FixedClock(now));
		var outcome = await registry.RunOnceAsync(default);
		Assert.Equal(1, outcome.Excluded);
		Assert.Equal(1, outcome.Promoted);
		Assert.Equal("trial_expired_insufficient_history", await ScalarAsync<string>(db,
			"SELECT reason FROM universe_scan_candidates WHERE universe_id=1"));
		Assert.Equal("promoted", await ScalarAsync<string>(db,
			"SELECT status FROM universe_scan_candidates WHERE universe_id=2"));
		Assert.Equal(0, (await new PostgresUniverseCandidateRegistry(db, new FixedClock(now.AddDays(1)))
			.RunOnceAsync(default)).Evaluated);
	}

	[Fact]
	public async Task DelayedEvaluationUsesOnlyCampaignFactsAndCanRecoverAnEarlierQualifiedWindow()
	{
		DateTime now = DateTime.UtcNow;
		DateTime first = now.AddDays(-40);
		DateTime deadline = first.AddDays(30);
		await using var db = fixture.CreateContext();
		await SeedCampaignAsync(db, 1, first);
		await SeedCampaignAsync(db, 2, first);
		await SaveSamplesAsync(db, 1, now, 1, 26, 0);
		await SaveSamplesAsync(db, 2, deadline, 2, 26, 0);
		await SaveSamplesAsync(db, 2, now, 1, 0, 0);
		await new PostgresUniverseCandidateRegistry(db, new FixedClock(now)).RunOnceAsync(default);
		Assert.Equal("excluded", await ScalarAsync<string>(db,
			"SELECT status FROM universe_scan_candidates WHERE universe_id=1"));
		Assert.Equal("promoted", await ScalarAsync<string>(db,
			"SELECT status FROM universe_scan_candidates WHERE universe_id=2"));
		Assert.False((await CandidateScheduler(db, now).GetGameStatusAsync(1, true, default)).Eligible);
		Assert.True((await CandidateScheduler(db, now).GetGameStatusAsync(2, true, default)).Eligible);
	}

	private static PostgresCandidateMonitoring CandidateScheduler(TrendsDbContext db, DateTime now) =>
		new(db, new PostgresJobQueue(db), new FixedClock(now),
			new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));

	private static Task SeedCampaignAsync(TrendsDbContext db, long id, DateTime first) => db.Database.ExecuteSqlInterpolatedAsync($"""
		INSERT INTO universe_scan_candidates (universe_id,status,reason,policy_version,first_observed_at_utc,
		    next_evaluation_at_utc,persisted_at_utc,expires_at_utc)
		VALUES ({id},'probation','test',{UniverseCandidatePolicy.Version},{first},{first},{first},{first.AddDays(45)})
		""");

	private static async Task SaveSamplesAsync(TrendsDbContext db, long id, DateTime now, int days, int ccu, int visits)
	{
		ObservationDto[] points = Enumerable.Range(0, days * 4 + 1).SelectMany(index =>
		{
			DateTime instant = now.AddHours(-index * 6);
			return new[] { Observation(id, "ccu", ccu, "concurrent_players", instant),
				Observation(id, "visits", visits, "count", instant) };
		}).ToArray();
		await new PostgresObservationStore(db).SaveAsync(null, points, default);
	}

	private static ObservationDto Observation(long id, string metric, int value, string unit, DateTime instant) =>
		new("roblox", id.ToString(), "game", metric, value, unit, instant, instant, instant, instant,
			null, null, "observed", "test", "test");

	private static DiscoveryOrigin Origin(long id, DateTime now, string source = "roblox_search") => new(id, source,
		Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"lifecycle:{source}:{id}"))).ToLowerInvariant(),
		now, "{}");

	private static async Task<T> ScalarAsync<T>(TrendsDbContext db, string sql)
	{
		await db.Database.OpenConnectionAsync();
		await using var command = db.Database.GetDbConnection().CreateCommand();
		command.CommandText = sql;
		return (T)(await command.ExecuteScalarAsync())!;
	}

	private sealed class FixedClock(DateTime now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(now, TimeSpan.Zero);
	}
}
