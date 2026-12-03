extern alias worker;

using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Monitoring;
using Roblox.Trends.Application.Sources;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using UniverseScanPeriodicWorker = worker::Roblox.Trends.Worker.UniverseScanPeriodicWorker;
using UniverseScanSettings = worker::Roblox.Trends.Worker.UniverseScanSettings;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;

namespace Roblox.Trends.Persistence.Tests;

public sealed class UniverseScanWorkerTests
{
	[Fact]
	public void ScanningIsDisabledByDefault()
	{
		IConfiguration configuration = Configuration("scheduler", false);
		WorkerSettings settings = WorkerSettings.Read(configuration);
		Assert.False(settings.EnableUniverseScan);
		Assert.False(UniverseScanSettings.Read(configuration, settings).Enabled);
	}

	[Theory]
	[InlineData("scheduler", "roblox", true)]
	[InlineData("collection", "roblox", true)]
	[InlineData("collection", "youtube", false)]
	[InlineData("analysis", "roblox", false)]
	[InlineData("cleanup", "roblox", false)]
	public void OptInOnlyAppliesToTheSchedulingAndRobloxCollectionRoles(string role, string source, bool expected)
	{
		IConfiguration configuration = Configuration(role, true, source);
		WorkerSettings settings = WorkerSettings.Read(configuration);
		Assert.Equal(expected, settings.EnableUniverseScan);
		Assert.Equal(expected, UniverseScanSettings.Read(configuration, settings).Enabled);
	}

	[Theory]
	[InlineData("Worker:CatalogStatistics:Enabled")]
	[InlineData("Worker:EnableCatalogMonitoring")]
	[InlineData("Roblox:SharedBudget:Enabled")]
	public void OptInRequiresStatisticsMonitoringAndTheSharedBudget(string missingRequirement)
	{
		IConfiguration configuration = Configuration("scheduler", true, overrides: new()
		{
			[missingRequirement] = "false"
		});
		Assert.Throws<InvalidOperationException>(() => WorkerSettings.Read(configuration));
	}

	[Fact]
	public void ExplicitBoundsArePreservedAndInvalidStartingIdsAreRejected()
	{
		IConfiguration configuration = Configuration("scheduler", true, overrides: new()
		{
			["Roblox:UniverseScan:StartingUniverseId"] = "1234567",
			["Roblox:UniverseScan:MaximumBatchesPerDay"] = "10",
			["Roblox:UniverseScan:MaximumRecheckBatchesPerDay"] = "2",
			["Roblox:UniverseScan:EmptyBatchesBeforePause"] = "3",
			["Roblox:UniverseScan:RecheckDays"] = "5"
		});
		UniverseScanOptions options = UniverseScanSettings.Read(configuration, WorkerSettings.Read(configuration));
		Assert.True(options.Enabled);
		Assert.Equal(1234567L, options.StartingUniverseId);
		Assert.Equal(10, options.MaximumBatchesPerDay);
		Assert.Equal(2, options.MaximumRecheckBatchesPerDay);
		Assert.Equal(3, options.EmptyBatchesBeforePause);
		Assert.Equal(5, options.RecheckDays);
		IConfiguration invalid = Configuration("scheduler", true, overrides: new()
		{
			["Roblox:UniverseScan:StartingUniverseId"] = "0"
		});
		Assert.Throws<ArgumentOutOfRangeException>(() => UniverseScanSettings.Read(invalid, WorkerSettings.Read(invalid)));
	}

	[Theory]
	[InlineData(false, false, 0, 0)]
	[InlineData(false, true, 0, 0)]
	[InlineData(true, false, 1, 0)]
	[InlineData(true, true, 1, 1)]
	public async Task RuntimeControlsGateNewDiscoveryIndependentlyFromCandidateEvaluation(
		bool candidates, bool maintenance, int expectedEvaluations, int expectedScans)
	{
		var spy = new SchedulingSpy(candidates, maintenance);
		var services = new ServiceCollection();
		services.AddSingleton<ISchedulerControlStore>(spy);
		services.AddSingleton<IUniverseCandidateRegistry>(spy);
		services.AddSingleton<IUniverseScanScheduler>(spy);
		await using var provider = services.BuildServiceProvider();
		var state = new WorkerHeartbeatState(TimeProvider.System);
		WorkerSettings settings = WorkerSettings.Read(Configuration("scheduler", true));
		using var service = new UniverseScanPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			settings, new UniverseScanOptions { Enabled = true }, state, TimeProvider.System,
			NullLogger<UniverseScanPeriodicWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			await WaitUntilAsync(() => state.Read().CycleUtc.HasValue);
			Assert.Null(state.Read().ErrorCode);
			Assert.Equal(expectedEvaluations, spy.Evaluations);
			Assert.Equal(expectedScans, spy.Scans);
			if (expectedScans > 0)
			{
				Assert.Equal(new[] { "evaluate", "scan" }, spy.Calls);
			}
		}
		finally
		{
			// Stop must cancel the polling delay promptly, without waiting for its interval.
			await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(2));
		}
	}

	[Theory]
	[InlineData("collection", true, true)]
	[InlineData("scheduler", false, true)]
	[InlineData("scheduler", true, false)]
	public async Task InapplicableOrDisabledPeriodicWorkerResolvesNoSchedulingServices(
		string role, bool enabled, bool optionsEnabled)
	{
		await using var provider = new ServiceCollection().BuildServiceProvider();
		WorkerSettings settings = WorkerSettings.Read(Configuration(role, enabled));
		using var service = new UniverseScanPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			settings, new UniverseScanOptions { Enabled = optionsEnabled },
			new WorkerHeartbeatState(TimeProvider.System), TimeProvider.System,
			NullLogger<UniverseScanPeriodicWorker>.Instance);
		await service.StartAsync(default);
		await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(2));
	}

	[Fact]
	public async Task SchedulingFailureRecordsARecognizedHeartbeatErrorAndRemainsCancellable()
	{
		var spy = new SchedulingSpy(true, true) { ThrowOnScan = true };
		var services = new ServiceCollection();
		services.AddSingleton<ISchedulerControlStore>(spy);
		services.AddSingleton<IUniverseCandidateRegistry>(spy);
		services.AddSingleton<IUniverseScanScheduler>(spy);
		await using var provider = services.BuildServiceProvider();
		var state = new WorkerHeartbeatState(TimeProvider.System);
		using var service = new UniverseScanPeriodicWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			WorkerSettings.Read(Configuration("scheduler", true)), new UniverseScanOptions { Enabled = true },
			state, TimeProvider.System, NullLogger<UniverseScanPeriodicWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			await WaitUntilAsync(() => state.Read().ErrorCode is not null);
			Assert.Equal("worker_loop_failed", state.Read().ErrorCode);
		}
		finally
		{
			await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(2));
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task CollectionClaimsScanJobsOnlyWhenExplicitlyEnabled(bool enabled)
	{
		var queue = new ClaimSpy();
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		await using var provider = services.BuildServiceProvider();
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			WorkerSettings.Read(Configuration("collection", enabled)), new WorkerHeartbeatState(TimeProvider.System),
			TimeProvider.System, NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			string[] types = await queue.ClaimedTypes.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(enabled, types.Contains(UniverseScanJobPayload.JobType));
			Assert.Contains("catalog_statistics", types);
			Assert.Contains("collection", types);
		}
		finally
		{
			await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(2));
		}
	}

	[Fact]
	public async Task CollectionDispatchesScanLeaseToTheDedicatedHandler()
	{
		var payload = new UniverseScanJobPayload([101, 102], DateTime.UtcNow.Date, 100, 0);
		var lease = new JobLease(Guid.NewGuid(), UniverseScanJobPayload.JobType,
			JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)), "roblox",
			Guid.NewGuid(), DateTime.UtcNow.AddMinutes(2), 1, null);
		var queue = new ClaimSpy(lease);
		var scan = new ScanHandlerSpy();
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		services.AddSingleton<IUniverseScanSource>(scan);
		services.AddSingleton<IUniverseScanStore>(scan);
		services.AddScoped<UniverseScanJobHandler>();
		await using var provider = services.BuildServiceProvider();
		var state = new WorkerHeartbeatState(TimeProvider.System);
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			WorkerSettings.Read(Configuration("collection", true)), state, TimeProvider.System,
			NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			var committed = await scan.Committed.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(lease.JobId, committed.Lease.JobId);
			Assert.Equal(payload.UniverseIds, committed.Payload.UniverseIds);
			Assert.Equal(new long[] { 101, 102 }, scan.RequestedIds);
			Assert.Null(state.Read().ErrorCode);
		}
		finally
		{
			await service.StopAsync(default).WaitAsync(TimeSpan.FromSeconds(2));
		}
	}

	private static IConfiguration Configuration(string role, bool enabled, string source = "roblox",
		Dictionary<string, string?>? overrides = null)
	{
		var values = new Dictionary<string, string?>
		{
			["Worker:Role"] = role, ["Worker:SourceId"] = source,
			["Roblox:UniverseScan:Enabled"] = enabled.ToString(),
			["Worker:CatalogStatistics:Enabled"] = "true",
			["Worker:EnableCatalogMonitoring"] = "true", ["Roblox:SharedBudget:Enabled"] = "true"
		};
		if (overrides is not null)
		{
			foreach (var pair in overrides)
			{
				values[pair.Key] = pair.Value;
			}
		}
		return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
	}

	private static async Task WaitUntilAsync(Func<bool> condition)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		while (condition() == false)
		{
			await Task.Delay(10, timeout.Token);
		}
	}

	private sealed class SchedulingSpy(bool candidates, bool maintenance) : ISchedulerControlStore,
		IUniverseCandidateRegistry, IUniverseScanScheduler
	{
		public int Evaluations { get; private set; }
		public int Scans { get; private set; }
		public bool ThrowOnScan { get; init; }
		public List<string> Calls { get; } = [];

		public Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken) =>
			Task.FromResult(new SchedulerControlState(false, false, candidates, maintenance, 1, DateTime.UtcNow));
		public Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update, CancellationToken cancellationToken) =>
			throw new NotSupportedException();
		public Task RegisterAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken) =>
			throw new NotSupportedException();
		public Task<UniverseCandidateEvaluationOutcome> RunOnceAsync(CancellationToken cancellationToken)
		{
			Evaluations++;
			Calls.Add("evaluate");
			return Task.FromResult(new UniverseCandidateEvaluationOutcome(1, 0, 0, true));
		}
		public Task<UniverseScanScheduleOutcome> RunOnceAsync(UniverseScanOptions options, CancellationToken cancellationToken)
		{
			Scans++;
			Calls.Add("scan");
			if (ThrowOnScan)
			{
				throw new InvalidOperationException("Synthetic scheduler failure.");
			}
			return Task.FromResult(new UniverseScanScheduleOutcome(false, "nothing_due"));
		}
	}

	private sealed class ScanHandlerSpy : IUniverseScanSource, IUniverseScanStore
	{
		public IReadOnlyList<long> RequestedIds { get; private set; } = [];
		public TaskCompletionSource<(JobLease Lease, UniverseScanJobPayload Payload)> Committed { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<UniverseScanBatch> ReadAsync(IReadOnlyList<long> universeIds, CancellationToken cancellationToken)
		{
			RequestedIds = universeIds.ToArray();
			return Task.FromResult(new UniverseScanBatch(SourceAvailability.Available, [], []));
		}
		public Task<bool> CommitAsync(JobLease lease, UniverseScanJobPayload request, UniverseScanBatch batch,
			CancellationToken cancellationToken)
		{
			Committed.TrySetResult((lease, request));
			return Task.FromResult(true);
		}
	}

	private sealed class ClaimSpy(JobLease? lease = null) : IJobQueue
	{
		private bool _claimed;
		public TaskCompletionSource<string[]> ClaimedTypes { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner,
			TimeSpan leaseDuration, CancellationToken cancellationToken)
		{
			Assert.Equal("roblox", sourceId);
			ClaimedTypes.TrySetResult(allowedJobTypes);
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
