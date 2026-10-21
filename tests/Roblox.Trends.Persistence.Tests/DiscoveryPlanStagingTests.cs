using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;

namespace Roblox.Trends.Persistence.Tests;

public sealed class DiscoveryPlanStagingTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task ConcurrentSchedulersFreezeOneWholeBatchAndIgnoreLaterResampling()
	{
		DiscoveryWorkPlan plan = Plan();
		async Task<DiscoveryPlanStageResult> Stage(int candidate)
		{
			await using var db = fixture.CreateContext();
			return await Queue(db).StagePlanOnceAsync(plan, Roots(plan, candidate * 10 + 1, candidate * 10 + 2), default);
		}
		DiscoveryPlanStageResult[] results = await Task.WhenAll(Enumerable.Range(1, 8).Select(Stage));
		Assert.Single(results, result => result.Status == DiscoveryPlanStageStatus.Staged);
		Assert.Equal(7, results.Count(result => result.Status == DiscoveryPlanStageStatus.AlreadyStaged));
		Assert.Equal(2, results.Sum(result => result.CreatedRoots));

		await using var check = fixture.CreateContext();
		var queue = Queue(check);
		Assert.Equal(DiscoveryPlanStageStatus.AlreadyStaged,
			(await queue.StagePlanOnceAsync(plan, Roots(plan, 999), default)).Status);
		var leasedSeeds = new List<long>();
		while (await queue.ClaimPlanAsync(plan.PlanKey, plan.SourceId, "stage-once", TimeSpan.FromMinutes(2), default) is { } lease)
		{
			leasedSeeds.Add(lease.Work.SeedUniverseId!.Value);
			Assert.True((await queue.CompletePageAsync(lease, new([], [], "complete"), default)).Owned);
		}
		Assert.Equal(2, leasedSeeds.Count);
		Assert.Equal(1, leasedSeeds.Min() % 10);
		Assert.Equal(leasedSeeds.Min() + 1, leasedSeeds.Max());
		Assert.DoesNotContain(999L, leasedSeeds);
		Assert.Equal(2, await CountAsync(check, "jobs"));
		Assert.Equal(2, await CountAsync(check, "discovery_work_paths"));
	}

	[Fact]
	public async Task EmptyOccurrenceRemainsFrozenUntilTheNextDistinctOccurrence()
	{
		await using var db = fixture.CreateContext();
		var queue = Queue(db);
		DiscoveryWorkPlan plan = Plan();
		Assert.Equal(new DiscoveryPlanStageResult(DiscoveryPlanStageStatus.Staged, 0),
			await queue.StagePlanOnceAsync(plan, [], default));
		Assert.Equal(DiscoveryPlanStageStatus.AlreadyStaged,
			(await queue.StagePlanOnceAsync(plan, Roots(plan, 1), default)).Status);
		Assert.Equal(0, await CountAsync(db, "jobs"));
		DiscoveryWorkPlan next = plan with { PlanKey = plan.PlanKey + "-next" };
		Assert.Equal(new DiscoveryPlanStageResult(DiscoveryPlanStageStatus.Staged, 1),
			await queue.StagePlanOnceAsync(next, Roots(next, 1), default));
		Assert.Equal(2, await CountAsync(db, "discovery_work_plans"));
		Assert.Equal(1, await CountAsync(db, "jobs"));
	}

	[Fact]
	public async Task MidBatchFailureRollsBackPlanRootsPathsAndJobsBeforeRecovery()
	{
		DiscoveryWorkPlan plan = Plan();
		await using (var failed = fixture.CreateContext())
		{
			var queue = new PostgresDiscoveryWorkQueue(failed,
				new FailSecondEnqueue(new PostgresJobQueue(failed)), new PostgresDiscoveryCatalog(failed));
			InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
				queue.StagePlanOnceAsync(plan, Roots(plan, 1, 2), default));
			Assert.Equal("fixture_crash_before_second_job", error.Message);
		}
		await using var recovered = fixture.CreateContext();
		foreach (string table in new[] { "jobs", "discovery_work_plans", "discovery_work_items", "discovery_work_paths" })
		{
			Assert.Equal(0, await CountAsync(recovered, table));
		}
		Assert.Equal(new DiscoveryPlanStageResult(DiscoveryPlanStageStatus.Staged, 2),
			await Queue(recovered).StagePlanOnceAsync(plan, Roots(plan, 1, 2), default));
		Assert.Equal(2, await CountAsync(recovered, "jobs"));
	}

	[Fact]
	public async Task SameOccurrenceRejectsPolicyMutationWithoutAppendingRoots()
	{
		await using var db = fixture.CreateContext();
		var queue = Queue(db);
		DiscoveryWorkPlan plan = Plan();
		await queue.StagePlanOnceAsync(plan, Roots(plan, 1), default);
		DiscoveryWorkPlan changed = plan with { MaximumWorkItems = 3 };
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			queue.StagePlanOnceAsync(changed, Roots(changed, 2), default));
		Assert.Equal(1, await CountAsync(db, "jobs"));
		Assert.Equal(1, await CountAsync(db, "discovery_work_items"));
	}

	[Fact]
	public async Task ExpiredOccurrenceCannotBeResampledBeforeCleanup()
	{
		DateTime now = DateTime.UtcNow;
		var clock = new MutableClock(now);
		await using var db = fixture.CreateContext(clock);
		var queue = Queue(db);
		DiscoveryWorkPlan plan = Plan() with { ExpiresAtUtc = now.AddHours(1) };
		await queue.StagePlanOnceAsync(plan, Roots(plan, 1), default);
		clock.UtcNow = now.AddHours(2);
		Assert.Equal(DiscoveryPlanStageStatus.PlanExpired,
			(await queue.StagePlanOnceAsync(plan, Roots(plan, 2), default)).Status);
		Assert.Equal(1, await CountAsync(db, "jobs"));
		Assert.Equal(1, await CountAsync(db, "discovery_work_plans"));
	}

	private static PostgresDiscoveryWorkQueue Queue(TrendsDbContext db) =>
		new(db, new PostgresJobQueue(db), new PostgresDiscoveryCatalog(db));

	private static DiscoveryWorkPlan Plan() => new("periodic-fixture-" + Guid.NewGuid().ToString("N"),
		"roblox_recommendations", DiscoverySourcePlanner.RecommendationsGraphVersion,
		new DateTime(DateTime.UtcNow.Ticks / 10 * 10, DateTimeKind.Utc).AddHours(1), 6);

	private static DiscoveryWorkRequest[] Roots(DiscoveryWorkPlan plan, params long[] ids) => ids.Select(id =>
		DiscoverySourcePlanner.RecommendationWork(plan, new(id, null, 0, 1, 1), new(id, [id]), 0)).ToArray();

	private static Task<int> CountAsync(TrendsDbContext db, string table)
	{
		string sql = table switch
		{
			"jobs" => "SELECT count(*)::int AS \"Value\" FROM jobs",
			"discovery_work_plans" => "SELECT count(*)::int AS \"Value\" FROM discovery_work_plans",
			"discovery_work_items" => "SELECT count(*)::int AS \"Value\" FROM discovery_work_items",
			"discovery_work_paths" => "SELECT count(*)::int AS \"Value\" FROM discovery_work_paths",
			_ => throw new ArgumentException("Unexpected fixture table.", nameof(table))
		};
		return db.Database.SqlQueryRaw<int>(sql).SingleAsync();
	}

	private sealed class MutableClock(DateTime now) : TimeProvider
	{
		public DateTime UtcNow { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(UtcNow);
	}

	private sealed class FailSecondEnqueue(IJobQueue inner) : IJobQueue
	{
		private int _calls;

		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken) => ++_calls == 2
			? throw new InvalidOperationException("fixture_crash_before_second_job")
			: inner.EnqueueAsync(request, cancellationToken);
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner,
			TimeSpan leaseDuration, CancellationToken cancellationToken) =>
			inner.ClaimAsync(allowedJobTypes, sourceId, owner, leaseDuration, cancellationToken);
		public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson,
			CancellationToken cancellationToken) => inner.RenewAsync(jobId, leaseToken, leaseDuration, checkpointJson, cancellationToken);
		public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) =>
			inner.CompleteAsync(jobId, leaseToken, resultId, cancellationToken);
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable,
			TimeSpan retryDelay, CancellationToken cancellationToken) =>
			inner.FailOrRetryAsync(jobId, leaseToken, errorCode, retryable, retryDelay, cancellationToken);
	}
}
