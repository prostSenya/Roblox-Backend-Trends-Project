using System.Text.Json;
using Roblox.Trends.Application.Discovery;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class DiscoveryBootstrapTests
{
	private static readonly DateTime s_start = new(2026, 10, 23, 12, 0, 0, DateTimeKind.Utc);

	[Fact]
	public void EquivalentUnicodeQueriesProduceStableFinitePlanAcrossRestarts()
	{
		var configuration = Configuration(["Pet  Simulator", "ＯＢＢＹ", "obby"]);
		var equivalent = Configuration(["OBBY", "pet simulator"]);
		DiscoveryWorkPlan plan = DiscoveryBootstrapPolicy.CreatePlan(configuration);
		Assert.Equal(plan, DiscoveryBootstrapPolicy.CreatePlan(equivalent));
		Assert.StartsWith("bootstrap91-", plan.PlanKey);
		Assert.Equal("roblox_search", plan.SourceId);
		Assert.Equal(DiscoverySourcePlanner.SearchVersion, plan.PlanVersion);
		Assert.Equal(4, plan.MaximumWorkItems);
		Assert.Equal(configuration.EndsAtUtc, plan.ExpiresAtUtc);
		Assert.Equal(PeriodicDiscoveryPolicy.SearchSessionId(plan),
			PeriodicDiscoveryPolicy.SearchSessionId(DiscoveryBootstrapPolicy.CreatePlan(equivalent)));
	}

	[Fact]
	public void EachImmutableSettingChangesThePlanIdentity()
	{
		var configuration = Configuration();
		string key = DiscoveryBootstrapPolicy.CreatePlan(configuration).PlanKey;
		DiscoveryBootstrapConfiguration[] changed =
		[
			configuration with { StartedAtUtc = s_start.AddSeconds(1) },
			configuration with { EndsAtUtc = configuration.EndsAtUtc.AddSeconds(-1) },
			configuration with { Queries = ["horror"] },
			configuration with { MaximumCatalogGames = 2000 },
			configuration with { PagesPerQuery = 1 }
		];
		Assert.All(changed, setting => Assert.NotEqual(key, DiscoveryBootstrapPolicy.CreatePlan(setting).PlanKey));
	}

	[Fact]
	public async Task MaximumPoolStagesEveryRootOnceAndDoesNotReadLiveSeeds()
	{
		var queue = new MemoryQueue();
		var clock = new MutableClock(s_start);
		var seeds = new ForbiddenSeeds();
		var planner = Planner(queue, clock, seeds);
		var phrases = Enumerable.Range(1, DiscoveryBootstrapPolicy.MaximumQueries).Select(i => "genre " + i).ToArray();
		var configuration = Configuration(phrases);
		Assert.Equal("staged", (await planner.StageBootstrapSearchAsync(configuration, default)).Status);
		Assert.Equal(48, queue.Roots.Count);
		Assert.Equal(48, queue.Roots.Select(root => root.WorkKey).Distinct().Count());
		Assert.Equal(96, queue.Plan!.MaximumWorkItems);
		Assert.All(queue.Roots, root =>
		{
			SearchDiscoveryPayload payload = JsonSerializer.Deserialize<SearchDiscoveryPayload>(root.RequestJson)!;
			Assert.Equal(2, payload.MaximumPages);
			Assert.Equal(0, payload.PageIndex);
			Assert.Null(payload.PageToken);
			Assert.Equal(DiscoveryBootstrapPolicy.Version, payload.GeneratorVersion);
			Assert.Equal(configuration.EndsAtUtc, root.Plan.ExpiresAtUtc);
		});
		clock.Now = s_start.AddHours(23);
		var restartedPlanner = Planner(queue, clock, seeds);
		Assert.Equal("already_staged", (await restartedPlanner.StageBootstrapSearchAsync(configuration, default)).Status);
		Assert.Equal(1, queue.StageCalls);
		Assert.Equal(0, seeds.Calls);
	}

	[Fact]
	public async Task RebuildingAbsentPlanUsesIdenticalRootKeysAndSession()
	{
		var configuration = Configuration();
		var first = new MemoryQueue();
		var second = new MemoryQueue();
		await Planner(first, new(s_start), new()).StageBootstrapSearchAsync(configuration, default);
		await Planner(second, new(s_start.AddHours(8)), new()).StageBootstrapSearchAsync(configuration, default);
		Assert.Equal(first.Plan, second.Plan);
		Assert.Equal(first.Roots, second.Roots);
	}

	[Theory]
	[InlineData(-1, "not_started")]
	[InlineData(24, "expired")]
	[InlineData(100, "expired")]
	public async Task OutsideWindowNeverReadsOrStagesQueue(int hours, string status)
	{
		var queue = new MemoryQueue();
		DiscoveryStageResult result = await Planner(queue, new(s_start.AddHours(hours)), new())
			.StageBootstrapSearchAsync(Configuration(), default);
		Assert.Equal(status, result.Status);
		Assert.Equal(0, queue.ReadCalls);
		Assert.Equal(0, queue.StageCalls);
	}

	[Fact]
	public async Task ExpiringDuringStatusReadDoesNotStageLateWork()
	{
		var clock = new MutableClock(s_start.AddHours(23));
		var queue = new MemoryQueue { OnRead = () => clock.Now = s_start.AddHours(24) };
		Assert.Equal("expired", (await Planner(queue, clock, new()).StageBootstrapSearchAsync(Configuration(), default)).Status);
		Assert.Equal(0, queue.StageCalls);
	}

	[Fact]
	public async Task NullConfigurationIsDisabledWithoutQueueAccess()
	{
		var queue = new MemoryQueue();
		Assert.Equal("disabled", (await Planner(queue, new(s_start), new()).StageBootstrapSearchAsync(null, default)).Status);
		Assert.Equal(0, queue.ReadCalls);
		Assert.Equal(0, queue.StageCalls);
	}

	[Fact]
	public void ActivityUsesInclusiveStartExclusiveDeadline()
	{
		var configuration = Configuration();
		Assert.False(DiscoveryBootstrapPolicy.IsActive(configuration, s_start.AddTicks(-1)));
		Assert.True(DiscoveryBootstrapPolicy.IsActive(configuration, s_start));
		Assert.True(DiscoveryBootstrapPolicy.IsActive(configuration, configuration.EndsAtUtc.AddTicks(-1)));
		Assert.False(DiscoveryBootstrapPolicy.IsActive(configuration, configuration.EndsAtUtc));
		Assert.Throws<ArgumentException>(() => DiscoveryBootstrapPolicy.IsActive(configuration, DateTime.SpecifyKind(s_start, DateTimeKind.Unspecified)));
	}

	[Fact]
	public void InvalidInputsAreRejectedBeforeAPlanCanBeConstructed()
	{
		var configuration = Configuration();
		DiscoveryBootstrapConfiguration[] invalid =
		[
			configuration with { StartedAtUtc = DateTime.SpecifyKind(s_start, DateTimeKind.Local) },
			configuration with { EndsAtUtc = DateTime.SpecifyKind(configuration.EndsAtUtc, DateTimeKind.Unspecified) },
			configuration with { EndsAtUtc = s_start },
			configuration with { EndsAtUtc = s_start.AddHours(24).AddTicks(1) },
			configuration with { MaximumCatalogGames = 0 },
			configuration with { MaximumCatalogGames = 3001 },
			configuration with { PagesPerQuery = 0 },
			configuration with { PagesPerQuery = 3 },
			configuration with { Queries = [] },
			configuration with { Queries = Enumerable.Range(0, 49).Select(i => i.ToString()).ToArray() },
			configuration with { Queries = ["  "] },
			configuration with { Queries = ["pet\nsimulator"] },
			configuration with { Queries = [new string('a', 129)] }
		];
		Assert.All(invalid, setting => Assert.Throws<ArgumentException>(() => DiscoveryBootstrapPolicy.CreatePlan(setting)));
	}

	private static DiscoveryBootstrapConfiguration Configuration(IReadOnlyList<string>? queries = null) =>
		new(s_start, s_start.AddHours(24), queries ?? ["obby", "simulator"]);

	private static PeriodicDiscoveryPlanner Planner(MemoryQueue queue, MutableClock clock, ForbiddenSeeds seeds) =>
		new(queue, new DiscoveryQueryGenerator(seeds), seeds, seeds, clock);

	private sealed class MutableClock(DateTime now) : TimeProvider
	{
		public DateTime Now { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(Now);
	}

	private sealed class ForbiddenSeeds : IDiscoveryQuerySeedSource, IDiscoveryRecommendationSeedSource, IDiscoveryCreatorSeedSource
	{
		public int Calls { get; private set; }
		public Task<IReadOnlyList<DiscoveryQuerySeed>> ReadRetainedSeedsAsync(int limit, CancellationToken cancellationToken)
		{
			Calls++;
			throw new InvalidOperationException("Bootstrap must not regenerate its query pool.");
		}
		public Task<IReadOnlyList<long>> ReadRecentUniverseIdsAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<IReadOnlyList<DiscoveryCreatorSeed>> ReadTypedCreatorsAsync(int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
	}

	private sealed class MemoryQueue : IDiscoveryWorkQueue
	{
		public DiscoveryWorkPlan? Plan { get; private set; }
		public IReadOnlyList<DiscoveryWorkRequest> Roots { get; private set; } = [];
		public int StageCalls { get; private set; }
		public int ReadCalls { get; private set; }
		public Action? OnRead { get; init; }

		public Task<DiscoveryPlanStatus?> ReadPlanStatusAsync(string planKey, CancellationToken cancellationToken)
		{
			ReadCalls++;
			OnRead?.Invoke();
			return Task.FromResult(Plan?.PlanKey == planKey
				? new DiscoveryPlanStatus(planKey, Roots.Count, Plan.MaximumWorkItems, Roots.Count, 0, 0, 0, 0, 0, 0)
				: null);
		}
		public Task<DiscoveryPlanStageResult> StagePlanOnceAsync(DiscoveryWorkPlan plan, IReadOnlyList<DiscoveryWorkRequest> roots, CancellationToken cancellationToken)
		{
			StageCalls++;
			if (Plan?.PlanKey == plan.PlanKey)
			{
				return Task.FromResult(new DiscoveryPlanStageResult(DiscoveryPlanStageStatus.AlreadyStaged, 0));
			}
			Plan = plan;
			Roots = roots.ToArray();
			return Task.FromResult(new DiscoveryPlanStageResult(DiscoveryPlanStageStatus.Staged, roots.Count));
		}
		public Task<DiscoveryEnqueueResult> EnqueueAsync(DiscoveryWorkRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryWorkLease?> ClaimAsync(string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryCommitResult> CompletePageAsync(DiscoveryWorkLease lease, DiscoveryPageResult result, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<int> ProcessPendingPathReplaysAsync(int maximumPaths, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<DiscoveryPermit> ReservePermitAsync(DiscoveryRouteBudget budget, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task DeferRouteAsync(string routeKey, string scopeKey, TimeSpan retryAfter, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
