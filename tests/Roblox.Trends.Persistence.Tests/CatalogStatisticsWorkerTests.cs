extern alias worker;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using CatalogStatisticsPeriodicWorker = worker::Roblox.Trends.Worker.CatalogStatisticsPeriodicWorker;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;

namespace Roblox.Trends.Persistence.Tests;

public sealed class CatalogStatisticsWorkerTests
{
	[Fact]
	public void StatisticsIsDisabledByDefault() => Assert.False(Read("scheduler", false).EnableCatalogStatistics);

	[Theory]
	[InlineData("scheduler", "roblox", true)]
	[InlineData("collection", "roblox", true)]
	[InlineData("analysis", "roblox", false)]
	[InlineData("collection", "youtube", false)]
	public void ExplicitOptInOnlyAppliesToRobloxSchedulingAndCollection(string role, string source, bool expected) =>
		Assert.Equal(expected, Read(role, true, source).EnableCatalogStatistics);

	[Fact]
	public void StatisticsRequiresSharedBudget() => Assert.Throws<InvalidOperationException>(() =>
		Read("scheduler", true, budget: false));

	[Theory]
	[InlineData(true, true, true)]
	[InlineData(true, false, false)]
	[InlineData(false, true, true)]
	[InlineData(false, false, true)]
	public async Task BatchSchedulingHonorsIndependentMeasurementControlsAndPreservesClassification(
		bool chartsMeasurements, bool candidates, bool candidateFeature)
	{
		var spy = new SchedulerSpy(chartsMeasurements, candidates);
		await RunAsync(spy, true, candidateFeature);
		Assert.Equal((true, chartsMeasurements), Assert.Single(spy.ChartsCalls));
		Assert.Equal(candidates && candidateFeature ? 1 : 0, spy.ClassificationCalls);
		Assert.Empty(spy.StatisticsCalls);
		await RunStatisticsAsync(spy, candidateFeature);
		if (chartsMeasurements || candidates && candidateFeature)
			Assert.Equal((chartsMeasurements, candidates && candidateFeature), Assert.Single(spy.StatisticsCalls));
		else Assert.Empty(spy.StatisticsCalls);
	}

	[Fact]
	public async Task LegacyModeKeepsExistingMeasurementSchedulerAndDoesNotResolveBatchService()
	{
		var spy = new SchedulerSpy(true, true);
		await RunAsync(spy, false, true);
		Assert.Equal((true, true), Assert.Single(spy.ChartsCalls));
		Assert.Equal(1, spy.ClassificationCalls);
		Assert.Empty(spy.StatisticsCalls);
	}

	[Fact]
	public async Task GlobalPauseCreatesNoStatisticsOrLegacyWork()
	{
		var spy = new SchedulerSpy(false, false, discovery: false);
		await RunAsync(spy, true, true);
		Assert.Empty(spy.ChartsCalls);
		Assert.Empty(spy.StatisticsCalls);
		Assert.Equal(0, spy.ClassificationCalls);
		await RunStatisticsAsync(spy, true);
		Assert.Empty(spy.StatisticsCalls);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task CollectionOnlyClaimsStatisticsWhenOptedIn(bool enabled)
	{
		var queue = new ClaimSpy();
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		await using var provider = services.BuildServiceProvider();
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(), Read("collection", enabled),
			new WorkerHeartbeatState(TimeProvider.System), TimeProvider.System, NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			string[] allowed = await queue.Types.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(enabled, allowed.Contains(CatalogStatisticsJobPayload.JobType));
			Assert.Contains("collection", allowed);
		}
		finally { await service.StopAsync(default); }
	}

	[Fact]
	public async Task FastModeRoutesLegacyCollectionToMetadataWithoutRecollectingStatistics()
	{
		var lease = new JobLease(Guid.NewGuid(), "collection", "{\"universeId\":42}", "roblox",
			Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);
		var queue = new ClaimSpy(lease);
		var store = new FreshMetadataStore();
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		services.AddSingleton<IObservationStore>(store);
		services.AddSingleton<IGameMetadataFreshnessReader>(store);
		services.AddSingleton(TimeProvider.System);
		services.AddScoped<CatalogMetadataJobHandler>();
		await using var provider = services.BuildServiceProvider();
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(), Read("collection", true),
			new WorkerHeartbeatState(TimeProvider.System), TimeProvider.System, NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			Guid completed = await store.Completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(lease.JobId, completed);
		}
		finally { await service.StopAsync(default); }
	}

	private static WorkerSettings Read(string role, bool enabled, string source = "roblox", bool budget = true) =>
		WorkerSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
		{
			["Worker:Role"] = role, ["Worker:SourceId"] = source,
			["Worker:CatalogStatistics:Enabled"] = enabled.ToString(),
			["Roblox:SharedBudget:Enabled"] = budget.ToString()
		}).Build());

	private static async Task RunAsync(SchedulerSpy spy, bool batch, bool candidates)
	{
		var services = new ServiceCollection();
		services.AddSingleton<ISchedulerControlStore>(spy);
		services.AddSingleton<IChartsMonitoringScheduler>(spy);
		services.AddSingleton<ICandidateMonitoringScheduler>(spy);
		if (batch) services.AddSingleton<ICatalogStatisticsScheduler>(spy);
		await using var provider = services.BuildServiceProvider();
		var state = new WorkerHeartbeatState(TimeProvider.System);
		var settings = Read("scheduler", batch) with { EnableCatalogMonitoring = candidates };
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(), settings,
			state, TimeProvider.System, NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		try
		{
			while (state.Read().CycleUtc is null)
			{
				Assert.Null(state.Read().ErrorCode);
				await Task.Delay(10, timeout.Token);
			}
		}
		finally { await service.StopAsync(default); }
		Assert.Null(state.Read().ErrorCode);
	}

	private static async Task RunStatisticsAsync(SchedulerSpy spy, bool candidates)
	{
		var services = new ServiceCollection();
		services.AddSingleton<ISchedulerControlStore>(spy);
		services.AddSingleton<ICatalogStatisticsScheduler>(spy);
		await using var provider = services.BuildServiceProvider();
		var state = new WorkerHeartbeatState(TimeProvider.System);
		using var service = new CatalogStatisticsPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			Read("scheduler", true) with { EnableCatalogMonitoring = candidates }, state, TimeProvider.System,
			NullLogger<CatalogStatisticsPeriodicWorker>.Instance);
		await service.StartAsync(default);
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		try
		{
			while (state.Read().CycleUtc is null)
			{
				Assert.Null(state.Read().ErrorCode);
				await Task.Delay(10, timeout.Token);
			}
		}
		finally { await service.StopAsync(default); }
		Assert.Null(state.Read().ErrorCode);
	}

	private sealed class SchedulerSpy(bool charts, bool candidates, bool discovery = true) :
		ISchedulerControlStore, IChartsMonitoringScheduler, ICandidateMonitoringScheduler, ICatalogStatisticsScheduler
	{
		public List<(bool, bool)> ChartsCalls { get; } = [];
		public List<(bool, bool)> StatisticsCalls { get; } = [];
		public int ClassificationCalls { get; private set; }
		public Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken) =>
			Task.FromResult(new SchedulerControlState(discovery, charts, candidates, false, 1, DateTime.UtcNow));
		public Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken) =>
			throw new NotSupportedException();
		Task<ChartsScheduleOutcome> IChartsMonitoringScheduler.RunOnceAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<ChartsScheduleOutcome> RunOnceAsync(bool enableDiscovery, bool enableMeasurements, CancellationToken cancellationToken)
		{
			ChartsCalls.Add((enableDiscovery, enableMeasurements));
			return Task.FromResult(new ChartsScheduleOutcome(0, 0, false, 0, false));
		}
		Task<CandidateMonitoringOutcome> ICandidateMonitoringScheduler.RunOnceAsync(CancellationToken cancellationToken)
		{
			ClassificationCalls++;
			return Task.FromResult(new CandidateMonitoringOutcome(0, 0, 0, 0, true));
		}
		Task<CatalogStatisticsOutcome> ICatalogStatisticsScheduler.RunOnceAsync(bool chartsMeasurementsEnabled,
			bool candidateMonitoringEnabled, CancellationToken cancellationToken)
		{
			StatisticsCalls.Add((chartsMeasurementsEnabled, candidateMonitoringEnabled));
			return Task.FromResult(new CatalogStatisticsOutcome(0, 0, true));
		}
	}

	private sealed class FreshMetadataStore : IObservationStore, IGameMetadataFreshnessReader
	{
		public TaskCompletionSource<Guid> Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<DateTime?> GetObservedAtAsync(long universeId, CancellationToken cancellationToken)
		{
			Assert.Equal(42, universeId);
			return Task.FromResult<DateTime?>(DateTime.UtcNow.AddHours(-1));
		}
		public Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid leaseToken, GameMetadata? game,
			IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken)
		{
			Assert.Null(game);
			Assert.Empty(observations);
			Completed.TrySetResult(jobId);
			return Task.FromResult(true);
		}
	}

	private sealed class ClaimSpy(JobLease? lease = null) : IJobQueue
	{
		private bool _claimed;
		public TaskCompletionSource<string[]> Types { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner,
			TimeSpan leaseDuration, CancellationToken cancellationToken)
		{
			Assert.Equal("roblox", sourceId);
			Types.TrySetResult(allowedJobTypes);
			JobLease? result = _claimed ? null : lease;
			_claimed = true;
			return Task.FromResult(result);
		}
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
