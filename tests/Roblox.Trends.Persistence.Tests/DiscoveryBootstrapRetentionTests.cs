using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryBootstrapRetentionTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task BootstrapEvidenceSurvivesExecutionDeadlineWithoutRenewingExistingEvidence()
	{
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		var queue = new PostgresDiscoveryWorkQueue(db, new PostgresJobQueue(db), catalog);
		DateTime now = DateTime.UtcNow;
		var configuration = new DiscoveryBootstrapConfiguration(now.AddSeconds(-1), now.AddSeconds(10), ["Obby", "Tycoon"]);
		DiscoveryWorkPlan plan = DiscoveryBootstrapPolicy.CreatePlan(configuration);
		DiscoveryWorkRequest first = Search(plan, "Obby");
		await queue.StagePlanOnceAsync(plan, [first, Search(plan, "Tycoon")], default);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimPlanAsync(plan.PlanKey, "roblox_search", "retention", TimeSpan.FromMinutes(2), default));
		var fresh = new DiscoveryOrigin(1001, "roblox_search", new string('a', 64), now.AddHours(-2), "{}");
		var existing = new DiscoveryOrigin(1002, "roblox_search", new string('b', 64), now.AddHours(-3), "{}");
		string pathKey = await db.Database.SqlQuery<string>($"SELECT path_key AS \"Value\" FROM discovery_work_paths WHERE work_id={lease.Job.JobId}").SingleAsync();
		string[] identityParts = [lease.Job.JobId.ToString("D"), pathKey, existing.OriginKey];
		string identityText = string.Join("\n", identityParts.Select(part => $"{part.Length}:{part}"));
		string existingKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identityText))).ToLowerInvariant();
		await catalog.IngestAsync([existing with { OriginKey = existingKey }], now.AddDays(10), default);
		DateTime existingExpiry = await OriginExpiryAsync(db, 1002);
		Assert.True((await queue.CompletePageAsync(lease, new([fresh, existing], [], "complete"), default)).Owned);
		Assert.Equal(existingExpiry, await OriginExpiryAsync(db, 1002));
		DateTime freshExpiry = await OriginExpiryAsync(db, 1001);
		Assert.InRange(freshExpiry, now.AddDays(44), fresh.FetchedAtUtc.AddDays(45).AddTicks(10));

		// Let a short finite execution window expire against the real database clock.
		// Never rewrite retained facts: production immutability triggers remain enabled.
		TimeSpan remaining = configuration.EndsAtUtc - DateTime.UtcNow + TimeSpan.FromMilliseconds(250);
		if (remaining > TimeSpan.Zero)
		{
			await Task.Delay(remaining);
		}
		Assert.Null(await queue.ClaimPlanAsync(plan.PlanKey, "roblox_search", "after-deadline", TimeSpan.FromMinutes(2), default));
		Assert.Equal(new long[] { 1001, 1002 }, (await catalog.ListCandidatesAsync(10, null, default)).Select(candidate => candidate.UniverseId));
		Assert.Single(await catalog.GetOriginsAsync(1001, 10, default));
		Assert.Equal(2, await db.Database.SqlQueryRaw<long>("SELECT count(*) AS \"Value\" FROM discovery_candidates WHERE expires_at_utc>clock_timestamp()").SingleAsync());
	}

	[Fact]
	public async Task RegularSearchStillCapsEvidenceAtItsSourcePlanExpiry()
	{
		await using var db = fixture.CreateContext();
		var queue = new PostgresDiscoveryWorkQueue(db, new PostgresJobQueue(db), new PostgresDiscoveryCatalog(db));
		var plan = PeriodicDiscoveryPolicy.CreatePlan("roblox_search", new(true, false, false, ["Obby"], 0), DateTime.UtcNow);
		await queue.EnqueueAsync(Search(plan, "Obby"), default);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimPlanAsync(plan.PlanKey, "roblox_search", "regular", TimeSpan.FromMinutes(2), default));
		Assert.True((await queue.CompletePageAsync(lease,
			new([new(1003, "roblox_search", new string('c', 64), DateTime.UtcNow.AddSeconds(-1), "{}")], [], "complete"), default)).Owned);
		Assert.InRange(await OriginExpiryAsync(db, 1003), plan.ExpiresAtUtc.AddTicks(-10), plan.ExpiresAtUtc);
	}

	[Fact]
	public async Task ExpiringRegularSearchPlanHidesOnlyOriginAndRemovesMonitoringEligibility()
	{
		const long universeId = 1004;
		await using var db = fixture.CreateContext();
		var catalog = new PostgresDiscoveryCatalog(db);
		var queue = new PostgresDiscoveryWorkQueue(db, new PostgresJobQueue(db), catalog);
		DateTime now = await db.Database
			.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync();
		// Shorten the execution window without changing the source or retention rules.
		var plan = PeriodicDiscoveryPolicy.CreatePlan("roblox_search", new(true, false, false, ["Obby"], 0), now)
			with { ExpiresAtUtc = now.AddSeconds(5) };
		var staged = await queue.StagePlanOnceAsync(plan, [Search(plan, "Obby")], default);
		Assert.Equal(1, staged.CreatedRoots);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimPlanAsync(
			plan.PlanKey, plan.SourceId, "catalog-eligibility", TimeSpan.FromMinutes(2), default));
		var origin = new DiscoveryOrigin(universeId, plan.SourceId, new string('d', 64), now, "{}");
		var committed = await queue.CompletePageAsync(lease, new([origin], [], "complete"), default);
		Assert.True(committed.Owned);
		Assert.Equal(1, committed.NewOrigins);
		Assert.Equal(universeId, Assert.Single(await catalog.ListCandidatesAsync(10, null, default)).UniverseId);

		var eligible = db.Database.SqlQuery<bool>($"""
			SELECT EXISTS (SELECT 1 FROM universe_candidate_eligibility WHERE universe_id = {universeId}) AS "Value"
			""");
		Assert.True(await eligible.SingleAsync());
		// Production expiry is compared to the PostgreSQL clock. Wait without rewriting facts.
		DateTime expiry = await OriginExpiryAsync(db, universeId);
		TimeSpan remaining = expiry - DateTime.UtcNow + TimeSpan.FromMilliseconds(250);
		if (remaining > TimeSpan.Zero)
		{
			await Task.Delay(remaining);
		}

		Assert.Empty(await catalog.GetOriginsAsync(universeId, 10, default));
		Assert.Empty(await catalog.ListCandidatesAsync(10, null, default));
		Assert.False(await eligible.SingleAsync());
		Assert.True(await db.Database.SqlQuery<bool>($"""
			SELECT EXISTS (SELECT 1 FROM discovery_candidates
				WHERE universe_id = {universeId} AND expires_at_utc > statement_timestamp()) AS "Value"
			""").SingleAsync());
	}

	private static DiscoveryWorkRequest Search(DiscoveryWorkPlan plan, string query) => DiscoverySourcePlanner.SearchWork(plan,
		new(query, PeriodicDiscoveryPolicy.QueryKey(query), DiscoveryBootstrapPolicy.Version,
			PeriodicDiscoveryPolicy.SearchSessionId(plan), null, 0, 2), "{}");

	private static Task<DateTime> OriginExpiryAsync(TrendsDbContext db, long id) => db.Database
		.SqlQuery<DateTime>($"SELECT expires_at_utc AS \"Value\" FROM discovery_origins WHERE universe_id={id}").SingleAsync();
}
