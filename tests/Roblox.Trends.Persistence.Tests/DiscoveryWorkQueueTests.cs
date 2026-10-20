using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryWorkQueueTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task MultipleSeedsShareOneNetworkJobButRetainIndependentEvidenceAndLatePath()
	{
		await using var db = fixture.CreateContext();
		var queue = CreateQueue(db);
		var plan = Plan();
		var first = Request(plan, "game:123", 123, "[123]", 0);
		var other = Request(plan, "game:123", 456, "[456,123]", 1);
		var one = await queue.EnqueueAsync(first, default);
		var two = await queue.EnqueueAsync(other, default);
		Assert.Equal(DiscoveryEnqueueStatus.Created, one.Status);
		Assert.Equal(DiscoveryEnqueueStatus.PathAdded, two.Status);
		Assert.Equal(one.WorkId, two.WorkId);
		Assert.Equal(DiscoveryEnqueueStatus.Duplicate, (await queue.EnqueueAsync(other, default)).Status);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "test", TimeSpan.FromMinutes(2), default));
		var result = await queue.CompletePageAsync(lease,
			new([Origin(998, "first", lease.Work.Plan.SourceId)], [], "complete"), default);
		Assert.True(result.Owned);
		Assert.Equal(2, result.NewOrigins);
		Assert.Null(await queue.ClaimAsync(null, "test", TimeSpan.FromMinutes(2), default));
		var candidate = Assert.Single(await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(10, null, default));
		Assert.Equal(2, candidate.OriginCount);
		Assert.Equal(2, (await new PostgresDiscoveryCatalog(db).GetOriginsAsync(998, 10, default))
			.Select(x => x.SeedUniverseId).Distinct().Count());

		var late = Request(plan, "game:123", 789, "[789,123]", 1);
		Assert.Equal(DiscoveryEnqueueStatus.PathAdded, (await queue.EnqueueAsync(late, default)).Status);
		candidate = Assert.Single(await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(10, null, default));
		Assert.Equal(3, candidate.OriginCount);
		Assert.Equal(DiscoveryEnqueueStatus.Duplicate, (await queue.EnqueueAsync(late, default)).Status);
		Assert.Equal(3, Assert.Single(await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(10, null, default)).OriginCount);
	}

	[Fact]
	public async Task LostLeaseCannotCommitResultsAndRecoveryIsIdempotent()
	{
		await using var db = fixture.CreateContext();
		var queue = CreateQueue(db);
		var one = Request(Plan(), "node:10", 10, "[10]", 0);
		await queue.EnqueueAsync(one, default);
		var stale = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "before-restart", TimeSpan.FromMinutes(1), default));
		await db.Database.ExecuteSqlRawAsync("UPDATE jobs SET lease_until_utc = clock_timestamp()-INTERVAL '1 second' WHERE job_id = {0}", stale.Job.JobId);
		var recovered = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "after-restart", TimeSpan.FromMinutes(1), default));
		Assert.NotEqual(stale.Job.LeaseToken, recovered.Job.LeaseToken);
		var page = new DiscoveryPageResult([Origin(11, "node11", one.Plan.SourceId)], [], "complete");
		Assert.False((await queue.CompletePageAsync(stale, page, default)).Owned);
		Assert.Empty(await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(10, null, default));
		Assert.True((await queue.CompletePageAsync(recovered, page, default)).Owned);
		Assert.False((await queue.CompletePageAsync(stale, page, default)).Owned);
		Assert.Single(await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(10, null, default));
	}

	[Fact]
	public async Task WorkBoundDoesNotSilentlyCompleteMissingContinuation()
	{
		await using var db = fixture.CreateContext();
		var queue = CreateQueue(db);
		var plan = Plan() with { MaximumWorkItems = 1 };
		var first = Request(plan, "node:10", 10, "[10]", 0);
		await queue.EnqueueAsync(first, default);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "work-cap", TimeSpan.FromMinutes(1), default));
		var next = Request(plan, "node:11", 10, "[10,11]", 1);
		var commit = await queue.CompletePageAsync(lease, new([], [next], "complete"), default);
		Assert.True(commit.Owned);
		Assert.True(commit.Truncated);
		Assert.Equal(0, commit.NewWorkItems);
		await using var read = new NpgsqlConnection(fixture.ConnectionString);
		await read.OpenAsync();
		await using var command = new NpgsqlCommand("SELECT status,reason_code FROM discovery_work_items WHERE work_id=@id", read);
		command.Parameters.AddWithValue("id", lease.Job.JobId);
		await using var reader = await command.ExecuteReaderAsync();
		Assert.True(await reader.ReadAsync());
		Assert.Equal("partial", reader.GetString(0));
		Assert.Equal("frontier_bound_reached", reader.GetString(1));
	}

	[Fact]
	public async Task SharedRouteBudgetLimitsConcurrentWorkersAndHonorsRetryAfter()
	{
		var budget = new DiscoveryRouteBudget("roblox-route", "shared-egress-ip", 2,
			TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(30));
		async Task<bool> Reserve()
		{
			await using var db = fixture.CreateContext();
			return (await CreateQueue(db).ReservePermitAsync(budget, default)).Granted;
		}
		bool[] outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Reserve()));
		Assert.Single(outcomes.Where(granted => granted));
		await using var check = fixture.CreateContext();
		await CreateQueue(check).DeferRouteAsync("roblox-route", "shared-egress-ip", TimeSpan.FromMinutes(2), default);
		var denied = await CreateQueue(check).ReservePermitAsync(budget, default);
		Assert.False(denied.Granted);
		Assert.True(denied.RetryAtUtc > DateTime.UtcNow.AddMinutes(1));
	}

	[Fact]
	public async Task PathCapReturnsExplicitTruncationWithoutExtraNetworkJobs()
	{
		await using var db = fixture.CreateContext();
		var queue = CreateQueue(db);
		var plan = Plan() with { MaximumPathsPerWork = 1 };
		await queue.EnqueueAsync(Request(plan, "same", 1, "[1]", 0), default);
		Assert.Equal(DiscoveryEnqueueStatus.PathsFull,
			(await queue.EnqueueAsync(Request(plan, "same", 2, "[2]", 0), default)).Status);
		var lease = Assert.IsType<DiscoveryWorkLease>(await queue.ClaimAsync(null, "path-cap", TimeSpan.FromMinutes(1), default));
		Assert.True((await queue.CompletePageAsync(lease, new([], [], "partial", "paths_bound"), default)).Owned);
	}

	private static PostgresDiscoveryWorkQueue CreateQueue(TrendsDbContext db) =>
		new(db, new PostgresJobQueue(db), new PostgresDiscoveryCatalog(db));

	private static DiscoveryWorkPlan Plan() => new("task29-plan-" + Guid.NewGuid().ToString("N"),
		"roblox_recommendations", "task29-v1", DateTime.UtcNow.AddDays(1), 10);

	private static DiscoveryWorkRequest Request(DiscoveryWorkPlan plan, string key, long seed, string path, int depth) =>
		new(plan, key, "roblox-public", "{\"universeId\":123}", path, depth, seed);

	private static DiscoveryOrigin Origin(long id, string label, string source) =>
		new(id, source, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(label))).ToLowerInvariant(), DateTime.UtcNow.AddSeconds(-1), "{\"observed\":true}");
}
