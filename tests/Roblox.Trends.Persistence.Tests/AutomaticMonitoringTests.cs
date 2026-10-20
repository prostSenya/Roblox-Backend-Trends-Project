extern alias worker;

using System.Diagnostics;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Persistence;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class AutomaticMonitoringTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>, IAsyncLifetime
{
	public Task InitializeAsync() => fixture.ResetAsync();
	public Task DisposeAsync() => Task.CompletedTask;

	[Fact]
	public async Task WorkersDiscoverCollectAndResumeBothChartsAndGenreOnlyHistoryWithoutDuplicates()
	{
		// Fixture snapshots are historical so no future data or wall-clock waiting is needed.
		DateTime first = DateTime.UtcNow.Date.AddDays(-1).AddHours(6);
		await RunWorkersAsync(first, 3);
		await AssertStateAsync([first], 3);
		// Recreate both workers and their entire service provider against the retained state.
		await RunWorkersAsync(first, 3);
		await AssertStateAsync([first], 3);
		DateTime next = first.AddHours(6);
		await RunWorkersAsync(next, 6);
		await AssertStateAsync([next, first], 6);
	}

	private async Task RunWorkersAsync(DateTime time, int expectedCollections)
	{
		var clock = new FixedClock(time);
		var ticks = new TickCounter();
		IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Worker:Role"] = "scheduler",
			["Worker:EnableCatalogMonitoring"] = "true",
			["Roblox:SharedBudget:Enabled"] = "true"
		}).Build();
		var services = new ServiceCollection();
		services.AddSingleton(configuration);
		// PostgreSQL retention uses the real clock; scheduling and fixture observations use the test slot.
		services.AddTrendsPersistence(fixture.ConnectionString);
		services.AddScoped(provider => new PostgresChartsMonitoring(provider.GetRequiredService<TrendsDbContext>(),
			provider.GetRequiredService<IJobQueue>(), clock, provider.GetRequiredService<IObservationDeadlineStore>()));
		services.AddScoped<IChartsMonitoringScheduler>(provider =>
			new CountingScheduler(provider.GetRequiredService<PostgresChartsMonitoring>(), ticks));
		services.AddScoped(provider => new PostgresCandidateMonitoring(provider.GetRequiredService<TrendsDbContext>(),
			provider.GetRequiredService<IJobQueue>(), clock, provider.GetRequiredService<IObservationDeadlineStore>()));
		services.AddSingleton<IRobloxChartsSource>(new FixtureCharts(clock));
		services.AddSingleton<ITrendSourceAdapter>(new FixtureMeasurements());
		services.AddScoped<RobloxDiscoveryJobHandler>();
		services.AddScoped(provider => new CollectionJobHandler(provider.GetServices<ITrendSourceAdapter>(),
			provider.GetRequiredService<IObservationStore>(), clock));
		await using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
		WorkerSettings settings = WorkerSettings.Read(configuration) with
		{
			PollInterval = TimeSpan.FromMilliseconds(50), ScheduleInterval = TimeSpan.FromMilliseconds(50)
		};
		var scopes = serviceProvider.GetRequiredService<IServiceScopeFactory>();
		using var scheduler = new TrendWorker(scopes, settings, new WorkerHeartbeatState(clock), clock, NullLogger<TrendWorker>.Instance);
		using var collector = new TrendWorker(scopes, settings with { Role = "collection" }, new WorkerHeartbeatState(clock), clock, NullLogger<TrendWorker>.Instance);
		try
		{
			await collector.StartAsync(default);
			await scheduler.StartAsync(default);
			await WaitAsync(async () =>
			{
				await using var db = fixture.CreateContext();
				return await db.Jobs.CountAsync(job => job.JobType == "collection" && job.Status == "completed") == expectedCollections
					&& await db.Jobs.CountAsync(job => (job.JobType == RobloxDiscoveryJobs.JobType || job.JobType == RobloxDiscoveryJobs.GenreJobType)
						&& job.Status == "completed") == 2;
			});
			// Let the actual scheduler tick twice again after collection finishes to exercise same-slot deduplication.
			int completedAt = ticks.Completed;
			await WaitAsync(() => Task.FromResult(ticks.Completed >= completedAt + 2));
		}
		finally
		{
			using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			await scheduler.StopAsync(shutdown.Token);
			await collector.StopAsync(shutdown.Token);
		}
	}

	private async Task WaitAsync(Func<Task<bool>> condition)
	{
		var elapsed = Stopwatch.StartNew();
		while (elapsed.Elapsed < TimeSpan.FromSeconds(20))
		{
			if (await condition())
			{
				return;
			}
			await Task.Delay(50);
		}
		await using var db = fixture.CreateContext();
		var jobs = await db.Jobs.Select(job => new { job.JobType, job.Status, job.ErrorCode }).ToArrayAsync();
		Assert.Fail("Monitoring workers did not reach the expected state: " +
			string.Join(", ", jobs.Select(job => $"{job.JobType}:{job.Status}:{job.ErrorCode}")));
	}

	private async Task AssertStateAsync(DateTime[] observedAt, int collections)
	{
		await using var db = fixture.CreateContext();
		var jobs = await db.Jobs.ToArrayAsync();
		Assert.Equal(collections + 2, jobs.Length);
		Assert.All(jobs, job => Assert.Equal("completed", job.Status));
		Assert.Single(jobs, job => job.JobType == RobloxDiscoveryJobs.JobType);
		Assert.Single(jobs, job => job.JobType == RobloxDiscoveryJobs.GenreJobType);
		Assert.Equal(collections, jobs.Count(job => job.JobType == "collection"));
		Assert.Equal(2, await db.RobloxDiscoveryRuns.CountAsync());
		Assert.Equal(3, (await new PostgresDiscoveryCatalog(db).ListCandidatesAsync(20, null, default)).Count);
		long[] tracked = await db.Database.SqlQueryRaw<long>(
			"SELECT DISTINCT universe_id AS \"Value\" FROM roblox_chart_tracking_snapshots ORDER BY universe_id").ToArrayAsync();
		Assert.Equal(new long[] { 100, 200 }, tracked);
		var candidate = new PostgresCandidateMonitoring(db, new PostgresJobQueue(db), new FixedClock(observedAt[0]),
			new PostgresObservationDeadlineStore(db, new ConfigurationBuilder().Build()));
		Assert.Equal("active", (await candidate.GetGameStatusAsync(300, true, default)).Mode);
		Assert.Equal(collections * 2, await db.GameObservations.CountAsync());
		// Keep historical measurement slots, but read after their real database persistence timestamps.
		DateTime historyAsOfUtc = await db.Database.SqlQueryRaw<DateTime>(
			"SELECT statement_timestamp() AS \"Value\"").SingleAsync();
		var history = new PostgresGameGrowthReader(db);
		foreach (long id in new long[] { 100, 200, 300 })
		{
			foreach (string metric in new[] { "ccu", "visits" })
			{
				var page = await history.HistoryAsync(id, metric, historyAsOfUtc, null, null, 100, default);
				Assert.Equal(observedAt, page.Items.Select(item => item.ObservedAtUtc).ToArray());
				Assert.Equal(observedAt.Select(at => Value(id, metric, at)).ToArray(), page.Items.Select(item => item.Value).ToArray());
				Assert.Null(page.NextBeforeId);
			}
		}
	}

	private static decimal Value(long id, string metric, DateTime time) =>
		metric == "ccu" ? id + time.Hour : id * 100 + time.Hour;

	private sealed class FixedClock(DateTime time) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(time, TimeSpan.Zero);
	}

	private sealed class TickCounter
	{
		private int _completed;
		public int Completed => Volatile.Read(ref _completed);
		public void Increment() => Interlocked.Increment(ref _completed);
	}

	private sealed class CountingScheduler(PostgresChartsMonitoring inner, TickCounter ticks) : IChartsMonitoringScheduler
	{
		public async Task<ChartsScheduleOutcome> RunOnceAsync(CancellationToken cancellationToken)
		{
			ChartsScheduleOutcome outcome = await inner.RunOnceAsync(cancellationToken);
			ticks.Increment();
			return outcome;
		}
	}

	private sealed class FixtureMeasurements : ITrendSourceAdapter
	{
		public string SourceId => "roblox";

		public Task<SourceBatch<SourceEntity>> DiscoverAsync(DiscoveryRequest request, CancellationToken cancellationToken)
		{
			string id = Assert.Single(request.ExternalEntityIds);
			return Task.FromResult(new SourceBatch<SourceEntity>(SourceAvailability.Available,
				[new(id, "game", "Offline fixture " + id, null, "Fixture developer", long.Parse(id, CultureInfo.InvariantCulture) + 1)], null, null));
		}

		public Task<SourceBatch<ObservationDto>> CollectAsync(CollectionRequest request, CancellationToken cancellationToken)
		{
			string externalId = Assert.Single(request.ExternalEntityIds);
			long id = long.Parse(externalId, CultureInfo.InvariantCulture);
			DateTime at = request.Window.EndUtc;
			ObservationDto[] observations = [
				new("roblox", externalId, "game", "ccu", Value(id, "ccu", at), "concurrent_players",
					at, at, at, at, null, null, "observed", "offline-monitoring-fixture", "test-v1"),
				new("roblox", externalId, "game", "visits", Value(id, "visits", at), "count",
					at, at, at, at, null, null, "observed", "offline-monitoring-fixture", "test-v1")
			];
			return Task.FromResult(new SourceBatch<ObservationDto>(SourceAvailability.Available, observations, null, null));
		}
	}

	private sealed class FixtureCharts(FixedClock clock) : IRobloxChartsSource
	{
		public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, CancellationToken cancellationToken) =>
			DiscoverAsync(runId, RobloxDiscoveryPlan.Legacy, cancellationToken);

		public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, RobloxDiscoveryPlan plan, CancellationToken cancellationToken)
		{
			DateTime now = clock.GetUtcNow().UtcDateTime;
			bool genre = plan.Version == 2;
			var charts = RobloxGenreCatalog.Sorts.Where(sort => plan.SortIds.Contains(sort.SortId)).Select(sort =>
			{
				long? id = sort.SortId switch { "top-trending" => 100, "up-and-coming" => 200, "trending-in-action" => 300, _ => null };
				RobloxDiscoveryGameDto[] games = id.HasValue ? [new(id.Value, id.Value + 1, 1, "Offline fixture " + id, null, null, null, sort.Genre, false)] : [];
				return new RobloxDiscoveryChartDto(sort.SortId, sort.DisplayName, "available", "returned_slice_no_pagination",
					null, "country=all,device=all", now, "https://apis.roblox.com/explore-api/v1/get-sort-content", 1,
					null, false, games, genre ? sort.Kind : null, genre ? sort.Genre : null);
			}).ToArray();
			RobloxDiscoveryCatalogAuditDto? audit = genre ? new("complete", null, now, 1, 16, plan.SortIds) : null;
			return Task.FromResult(new RobloxDiscoveryRunDto(runId, "roblox", genre ? "roblox-charts-v1.1" : "roblox-charts-v1.0",
				"all", "all", now.AddSeconds(-1), now, "completed", charts,
				charts.SelectMany(chart => chart.Games).Select(game => game.UniverseId).Distinct().Order().ToArray(),
				PlanVersion: genre ? 2 : null, CatalogVersion: genre ? RobloxGenreCatalog.Version : null, CatalogAudit: audit));
		}
	}
}
