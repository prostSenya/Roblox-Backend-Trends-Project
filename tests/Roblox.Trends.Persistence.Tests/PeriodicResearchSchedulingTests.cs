extern alias worker;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Mechanics;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Infrastructure.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;
using DiscoveryPeriodicWorker = worker::Roblox.Trends.Worker.DiscoveryPeriodicWorker;
using PeriodicResearchSettings = worker::Roblox.Trends.Worker.PeriodicResearchSettings;
using ResearchSchedulePeriodicWorker = worker::Roblox.Trends.Worker.ResearchSchedulePeriodicWorker;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class PeriodicResearchSchedulingTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public async Task InitializeAsync()
	{
		await fixture.ResetAsync();
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlRawAsync("TRUNCATE trend_lifecycle_captures");
	}
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task PlannerFreezesAllFamiliesAcrossRestartAndOnlyStagesTheNewCurrentBucket()
	{
		DateTime now = DateTime.UtcNow;
		var clock = new MutableClock(now);
		var seeds = new Seeds(now) { Recommendations = [11, 22], Creators = [Creator(now, 1), Creator(now, 2)] };
		var configuration = new PeriodicDiscoveryConfiguration(true, true, true, ["Pet Simulator"], 1);
		await using (var db = fixture.CreateContext())
		{
			var planner = Planner(db, seeds, clock);
			foreach (string source in new[] { "roblox_search", "roblox_recommendations", "roblox_developer" })
			{
				Assert.Equal("staged", (await planner.StageCurrentAsync(source, configuration, default)).Status);
			}
			Assert.Equal(6, await db.Jobs.CountAsync());
		}
		seeds.Recommendations = [999];
		seeds.Creators = [];
		await using var restarted = fixture.CreateContext();
		var resumed = Planner(restarted, seeds, clock);
		foreach (string source in new[] { "roblox_search", "roblox_recommendations", "roblox_developer" })
		{
			Assert.Equal("already_staged", (await resumed.StageCurrentAsync(source, configuration, default)).Status);
		}
		Assert.Equal(6, await restarted.Jobs.CountAsync());
		Assert.Equal(1, seeds.RecommendationReads);
		Assert.Equal(1, seeds.CreatorReads);
		clock.UtcNow = now.AddDays(2);
		Assert.Equal("staged", (await resumed.StageCurrentAsync("roblox_search", configuration, default)).Status);
		Assert.Equal(8, await restarted.Jobs.CountAsync());
		Assert.Equal(4, await restarted.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM discovery_work_plans").SingleAsync());
	}

	[Fact]
	public async Task EmptySeedBatchDoesNotResampleWithinTheSameWindow()
	{
		var clock = new MutableClock(DateTime.UtcNow);
		var seeds = new Seeds(clock.UtcNow);
		var configuration = new PeriodicDiscoveryConfiguration(false, true, false, [], 0);
		await using var db = fixture.CreateContext();
		var planner = Planner(db, seeds, clock);
		Assert.Equal("no_retained_seeds", (await planner.StageCurrentAsync("roblox_recommendations", configuration, default)).Status);
		seeds.Recommendations = [1];
		Assert.Equal("already_staged_empty", (await planner.StageCurrentAsync("roblox_recommendations", configuration, default)).Status);
		Assert.Empty(await db.Jobs.ToArrayAsync());
		clock.UtcNow = clock.UtcNow.AddHours(6);
		Assert.Equal(1, (await planner.StageCurrentAsync("roblox_recommendations", configuration, default)).Created);
		Assert.Single(await db.Jobs.ToArrayAsync());
	}

	[Fact]
	public async Task ExecutorSkipsUnrelatedManualPlansAndAdvancesPastAFailingFamilyUnderTheSharedBudget()
	{
		DateTime now = DateTime.UtcNow;
		var clock = new MutableClock(now);
		var seeds = new Seeds(now) { Recommendations = [123], Creators = [Creator(now, 1)] };
		var configuration = new PeriodicDiscoveryConfiguration(true, true, true, ["Obby"], 0);
		Guid manualId;
		await using (var db = fixture.CreateContext())
		{
			var planner = Planner(db, seeds, clock);
			foreach (string source in new[] { "roblox_search", "roblox_recommendations", "roblox_developer" })
			{
				await planner.StageCurrentAsync(source, configuration, default);
			}
			var manualPlan = new DiscoveryWorkPlan("manual-unrelated-" + Guid.NewGuid().ToString("N"), "roblox_search",
				DiscoverySourcePlanner.SearchVersion, now.AddHours(1), 1);
			manualId = (await Queue(db).EnqueueAsync(DiscoverySourcePlanner.SearchWork(manualPlan,
				new("unrelated", new string('a', 64), "fixture", "manual", null, 0, 1), "{}"), default)).WorkId;
		}
		IConfiguration budgets = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Roblox:SharedBudget:Enabled"] = "true", ["Roblox:SharedBudget:RequestsPerMinute"] = "120",
			["Roblox:SharedBudget:MinimumIntervalMs"] = "1000"
		}).Build();
		var transport = new SourceTransport();
		var services = new ServiceCollection();
		services.AddTrendsPersistence(fixture.ConnectionString);
		services.AddSingleton(provider => new HttpClient(new RobloxSharedBudgetHandler(
			provider.GetRequiredService<IServiceScopeFactory>(), budgets, TimeProvider.System) { InnerHandler = transport }));
		services.AddSingleton(provider => new RobloxDiscoveryLivePageClient(provider.GetRequiredService<HttpClient>(), new(), TimeProvider.System));
		services.AddSingleton(provider => new RobloxCreatorGamesLivePageClient(provider.GetRequiredService<HttpClient>(), TimeProvider.System));
		await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		WorkerSettings settings = Settings("collection");
		using var worker = new DiscoveryPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			new PeriodicResearchSettings(configuration, false), settings, new WorkerHeartbeatState(clock), TimeProvider.System,
			NullLogger<DiscoveryPeriodicWorker>.Instance);
		try
		{
			await worker.StartAsync(default);
			await WaitAsync(async () =>
			{
				await using var db = fixture.CreateContext();
				return await db.Jobs.CountAsync(row => row.Status == "completed") == 2;
			}, worker.ExecuteTask);
		}
		finally
		{
			await worker.StopAsync(default);
		}
		await using var check = fixture.CreateContext();
		Assert.Equal(0, (await check.Jobs.SingleAsync(row => row.JobId == manualId)).AttemptCount);
		var search = Assert.Single(await check.Jobs.Where(row => row.SourceId == "roblox_search" && row.JobId != manualId).ToArrayAsync());
		Assert.Equal("queued", search.Status);
		Assert.Equal("discovery_http_error", search.ErrorCode);
		Assert.True(search.AvailableAtUtc > now);
		Assert.Contains(transport.Paths, path => path.Contains("omni-search", StringComparison.Ordinal));
		Assert.Contains(transport.Paths, path => path.Contains("recommendations", StringComparison.Ordinal));
		Assert.Contains(transport.Paths, path => path.Contains("/users/1/games", StringComparison.Ordinal));
		Assert.Equal(transport.Paths.Count, await check.Database.SqlQueryRaw<int>(
			"SELECT consumed AS \"Value\" FROM discovery_route_budgets WHERE route_key='roblox-http-shared-v1'").SingleAsync());
	}

	[Fact]
	public async Task DailySchedulerRespectsPauseRetriesOnlyCurrentDayAndPreservesMissingDayGap()
	{
		DateTime now = DateTime.UtcNow;
		if (now.TimeOfDay < TimeSpan.FromMinutes(5))
		{
			now = now.Date.AddMinutes(10);
		}
		var clock = new MutableClock(now);
		var early = new EarlyReader { FailMechanicVisits = true };
		var reads = new ReadCounter();
		var services = new ServiceCollection();
		services.AddTrendsPersistence(fixture.ConnectionString);
		services.AddScoped<ISchedulerControlStore>(provider => new CountingControls(
			new PostgresSchedulerControl(provider.GetRequiredService<TrendsDbContext>()), reads));
		services.AddScoped<ITrendLifecycleStore>(provider => new PostgresTrendLifecycleStore(
			provider.GetRequiredService<TrendsDbContext>(), early, clock));
		await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		await SetPausedAsync(true);
		using (var worker = CaptureWorker(provider, clock))
		{
			try
			{
				await worker.StartAsync(default);
				await WaitAsync(() => Task.FromResult(reads.Reads >= 2), worker.ExecuteTask);
				Assert.Equal(0, await CapturesAsync());
				await SetPausedAsync(false);
				await WaitAsync(async () => await CapturesAsync() == 3, worker.ExecuteTask);
				early.FailMechanicVisits = false;
				await WaitAsync(async () => await CapturesAsync() == 4, worker.ExecuteTask);
				int completedAt = reads.Reads;
				await WaitAsync(() => Task.FromResult(reads.Reads >= completedAt + 2), worker.ExecuteTask);
				Assert.Equal(4, await CapturesAsync());
			}
			finally
			{
				await worker.StopAsync(default);
			}
		}
		clock.UtcNow = now.AddDays(2);
		using (var restarted = CaptureWorker(provider, clock))
		{
			try
			{
				await restarted.StartAsync(default);
				await WaitAsync(async () => await CapturesAsync() == 8, restarted.ExecuteTask);
			}
			finally
			{
				await restarted.StopAsync(default);
			}
		}
		await using var db = fixture.CreateContext();
		Assert.Equal(new[] { now.Date, now.Date.AddDays(2) }, await db.TrendLifecycleCaptures
			.Select(row => row.DayUtc).Distinct().Order().ToArrayAsync());
		Assert.All(await db.TrendLifecycleCaptures.ToArrayAsync(), row => Assert.Equal(3, row.Days));
		TrendLifecycleReport history = await new PostgresTrendLifecycleStore(db, early, clock).ReadAsync("mechanic", "visits", 3, 3, default);
		Assert.Equal(2, history.CapturedDays);
		Assert.Equal(1, history.MissingCaptureDays);
		Assert.Empty(await db.Jobs.ToArrayAsync());
	}

	private static PeriodicDiscoveryPlanner Planner(TrendsDbContext db, Seeds seeds, TimeProvider clock) =>
		new(Queue(db), new DiscoveryQueryGenerator(seeds), seeds, seeds, clock);
	private static PostgresDiscoveryWorkQueue Queue(TrendsDbContext db) => new(db, new PostgresJobQueue(db), new PostgresDiscoveryCatalog(db));
	private static DiscoveryCreatorSeed Creator(DateTime now, long id) => new(DiscoveryCreatorKind.User, id, id * 100, new string('a', 64), now.AddMinutes(-1));
	private static WorkerSettings Settings(string role) => new(role, "roblox", TimeSpan.FromMilliseconds(20), TimeSpan.FromMinutes(2), TimeSpan.FromMilliseconds(20));
	private static ResearchSchedulePeriodicWorker CaptureWorker(IServiceProvider provider, TimeProvider clock) => new(
		provider.GetRequiredService<IServiceScopeFactory>(), new(new(false, false, false, [], 0), true),
		Settings("scheduler"), new WorkerHeartbeatState(clock), clock, NullLogger<ResearchSchedulePeriodicWorker>.Instance);
	private async Task<int> CapturesAsync()
	{
		await using var db = fixture.CreateContext();
		return await db.TrendLifecycleCaptures.CountAsync();
	}
	private async Task SetPausedAsync(bool paused)
	{
		await using var db = fixture.CreateContext();
		await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE scheduler_control SET charts_discovery_enabled={!paused}, charts_measurements_enabled={!paused}, candidate_monitoring_enabled={!paused}, catalog_maintenance_enabled={!paused}, revision=revision+1 WHERE id=1");
	}
	private static async Task WaitAsync(Func<Task<bool>> condition, Task? backgroundTask = null)
	{
		var elapsed = Stopwatch.StartNew();
		while (elapsed.Elapsed < TimeSpan.FromSeconds(20))
		{
			if (backgroundTask is { IsFaulted: true })
			{
				await backgroundTask;
			}
			if (backgroundTask is { IsCompleted: true })
			{
				Assert.Fail("Fixture worker stopped before reaching the expected durable state.");
			}
			if (await condition())
			{
				return;
			}
			await Task.Delay(20);
		}
		Assert.Fail("Bounded fixture worker did not reach the expected durable state.");
	}

	private sealed class MutableClock(DateTime now) : TimeProvider
	{
		public DateTime UtcNow { get; set; } = now;
		public override DateTimeOffset GetUtcNow() => new(UtcNow);
	}
	private sealed class Seeds(DateTime now) : IDiscoveryQuerySeedSource, IDiscoveryRecommendationSeedSource, IDiscoveryCreatorSeedSource
	{
		public IReadOnlyList<long> Recommendations { get; set; } = [];
		public IReadOnlyList<DiscoveryCreatorSeed> Creators { get; set; } = [];
		public int RecommendationReads { get; private set; }
		public int CreatorReads { get; private set; }
		public Task<IReadOnlyList<DiscoveryQuerySeed>> ReadRetainedSeedsAsync(int limit, CancellationToken cancellationToken) =>
			Task.FromResult<IReadOnlyList<DiscoveryQuerySeed>>([new(1, "Obby Escape", null, new string('b', 64), now.AddMinutes(-1), now.AddDays(10), "roblox_search")]);
		public Task<IReadOnlyList<long>> ReadRecentUniverseIdsAsync(int limit, CancellationToken cancellationToken)
		{
			RecommendationReads++;
			return Task.FromResult(Recommendations);
		}
		public Task<IReadOnlyList<DiscoveryCreatorSeed>> ReadTypedCreatorsAsync(int limit, CancellationToken cancellationToken)
		{
			CreatorReads++;
			return Task.FromResult(Creators);
		}
	}
	private sealed class SourceTransport : HttpMessageHandler
	{
		public ConcurrentQueue<string> Paths { get; } = new();
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			string path = request.RequestUri!.AbsolutePath;
			Paths.Enqueue(path);
			bool search = path.Contains("omni-search", StringComparison.Ordinal);
			return Task.FromResult(new HttpResponseMessage(search ? HttpStatusCode.InternalServerError : HttpStatusCode.OK)
			{
				Content = new StringContent(path.Contains("recommendations", StringComparison.Ordinal) ? "{\"games\":[]}" : "{\"data\":[]}")
			});
		}
	}
	private sealed class EarlyReader : IEarlyTrendSignalReader
	{
		public bool FailMechanicVisits { get; set; }
		public Task<EarlySignalReport> ReadAsync(string labelType, string metric, int days, DateTime asOfUtc, CancellationToken cancellationToken) =>
			FailMechanicVisits && labelType == "mechanic" && metric == "visits"
				? throw new InvalidOperationException("fixture_signal_unavailable")
				: Task.FromResult(new EarlySignalReport("complete", labelType, metric, "count", days, asOfUtc,
					"fixture", "fixture", "retained", "actual", 0, 0, []));
	}
	private sealed class ReadCounter
	{
		public int Reads;
	}
	private sealed class CountingControls(ISchedulerControlStore inner, ReadCounter count) : ISchedulerControlStore
	{
		public async Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken)
		{
			Interlocked.Increment(ref count.Reads);
			return await inner.ReadAsync(cancellationToken);
		}
		public Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken) => inner.TryUpdateAsync(update, cancellationToken);
	}
}
