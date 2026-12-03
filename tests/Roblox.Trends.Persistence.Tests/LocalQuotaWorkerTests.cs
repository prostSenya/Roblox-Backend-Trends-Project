extern alias worker;

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;

namespace Roblox.Trends.Persistence.Tests;

public sealed class LocalQuotaWorkerTests
{
	[Theory]
	[InlineData("shared_rate_limited", 6, 0, false)]
	[InlineData("shared_rate_limited", 6, 0, true)]
	[InlineData("shared_budget_unavailable", 0, 3, false)]
	[InlineData("rate_limited", 0, 3, false)]
	[InlineData("shared_rate_limited", 6, 0, false, 0)]
	[InlineData("shared_rate_limited", 6, 0, false, null)]
	[InlineData("shared_rate_limited", 0, 1, false, 172800)]
	public async Task OnlyLocalQuotaWaitSurvivesMoreThanThreeClaims(string reason, int expectedDeferrals, int expectedFailures, bool charts, int? retrySeconds = 4)
	{
		var clock = new AdvancingClock();
		var queue = new QueueSpy(clock, charts, retrySeconds);
		using var transport = new GateTransport(clock, reason, retrySeconds);
		using var client = new HttpClient(transport);
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		services.AddSingleton<ITrendSourceAdapter>(new RobloxSourceAdapter(client, clock));
		services.AddSingleton<IObservationStore>(queue);
		services.AddSingleton<TimeProvider>(clock);
		services.AddScoped<CatalogStatisticsJobHandler>();
		services.AddScoped<RobloxDiscoveryJobHandler>();
		services.AddSingleton<IRobloxChartsSource>(new ChartsSource(clock));
		services.AddSingleton<IRobloxDiscoveryRunStore>(queue);
		await using var provider = services.BuildServiceProvider();
		var heartbeat = new WorkerHeartbeatState(clock);
		using var service = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(),
			new WorkerSettings("collection", "roblox", TimeSpan.FromMilliseconds(5), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5))
			{ EnableCatalogStatistics = true }, heartbeat, clock, NullLogger<TrendWorker>.Instance);
		await service.StartAsync(default);
		try
		{
			bool success = await queue.Finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.Equal(expectedFailures == 0, success);
			Assert.Equal(expectedDeferrals, queue.Deferrals);
			Assert.Equal(expectedFailures, queue.Failures);
			if (success)
			{
				Assert.Equal(charts ? 0 : 7, transport.Calls);
				Assert.Equal(1, queue.Attempts);
				Assert.Null(heartbeat.Read().ErrorCode);
			}
		}
		finally { await service.StopAsync(default); }
	}

	private sealed class ChartsSource(AdvancingClock clock) : IRobloxChartsSource
	{
		private int _calls;
		public Task<RobloxDiscoveryRunDto> DiscoverAsync(Guid runId, CancellationToken cancellationToken)
		{
			if (++_calls <= 6) throw new RobloxSharedBudgetDeferredException("shared_rate_limited", clock.GetUtcNow().UtcDateTime.AddSeconds(4));
			DateTime now = clock.GetUtcNow().UtcDateTime;
			return Task.FromResult(new RobloxDiscoveryRunDto(runId, "roblox", "fixture", "all", "all", now, now, "completed", [], []));
		}
	}

	private sealed class AdvancingClock : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 10, 23, 12, 0, 0, TimeSpan.Zero);
		public override DateTimeOffset GetUtcNow() => _now;
		public void AdvanceTo(DateTime value) => _now = new DateTimeOffset(value);
	}

	private sealed class GateTransport(AdvancingClock clock, string reason, int? retrySeconds) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
		{
			Calls++;
			if (reason != "rate_limited" && Calls <= 6)
				throw new RobloxSharedBudgetDeferredException(reason, retrySeconds is { } seconds ? clock.GetUtcNow().UtcDateTime.AddSeconds(seconds) : null);
			if (reason == "rate_limited")
			{
				var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
				response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
				return Task.FromResult(response);
			}
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
			{ Content = new StringContent("{\"data\":[{\"id\":123,\"name\":\"Test\",\"playing\":7,\"visits\":42}]}") });
		}
	}

	private sealed class QueueSpy(AdvancingClock clock, bool charts, int? retrySeconds) : IJobQueue, IObservationStore, IRobloxDiscoveryRunStore
	{
		private bool _available = true;
		private readonly Guid _id = Guid.NewGuid();
		public int Attempts { get; private set; }
		public int Deferrals { get; private set; }
		public int Failures { get; private set; }
		public TaskCompletionSource<bool> Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<JobLease?> ClaimAsync(string[] types, string? source, string owner, TimeSpan duration, CancellationToken token)
		{
			if (!_available) return Task.FromResult<JobLease?>(null);
			_available = false;
			return Task.FromResult<JobLease?>(new(_id, charts ? RobloxDiscoveryJobs.JobType : CatalogStatisticsJobPayload.JobType,
				charts ? "{\"country\":\"all\",\"device\":\"all\",\"sortIds\":[\"top-trending\",\"up-and-coming\"]}"
					: "{\"universeIds\":[123]}", "roblox", Guid.NewGuid(), clock.GetUtcNow().UtcDateTime.Add(duration), ++Attempts, null));
		}
		public Task<bool> DeferAsync(Guid jobId, Guid token, string reason, DateTime retryAt, CancellationToken cancellationToken)
		{
			Assert.Equal("shared_rate_limited", reason);
			Assert.True(retryAt >= clock.GetUtcNow().UtcDateTime.AddSeconds(Math.Max(1, retrySeconds ?? 1)));
			clock.AdvanceTo(retryAt); Deferrals++; Attempts--; _available = true;
			return Task.FromResult(true);
		}
		public Task<bool> FailOrRetryAsync(Guid id, Guid token, string reason, bool retryable, TimeSpan delay, CancellationToken ct)
		{
			Failures++;
			if (retrySeconds > 86400)
			{
				Assert.Equal("source_retry_after_exceeds_job_budget", reason);
				Assert.False(retryable);
			}
			if (Attempts >= 3 || !retryable) Finished.TrySetResult(false);
			else { clock.AdvanceTo(clock.GetUtcNow().UtcDateTime.Add(delay)); _available = true; }
			return Task.FromResult(true);
		}
		public Task<bool> SaveAndCompleteAsync(Guid id, Guid token, GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken ct)
		{ Assert.Contains(observations, item => item.MetricKey == "ccu" && item.Value == 7); Finished.TrySetResult(true); return Task.FromResult(true); }
		public Task<bool> RenewAsync(Guid id, Guid token, TimeSpan duration, string? checkpoint, CancellationToken ct) => Task.FromResult(true);
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken ct) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid id, Guid token, Guid? result, CancellationToken ct) => throw new NotSupportedException();
		public Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations, CancellationToken ct) => throw new NotSupportedException();
		public Task<bool> SaveAndCompleteAsync(Guid id, Guid token, RobloxDiscoveryRunDto run, CancellationToken ct)
		{ Finished.TrySetResult(true); return Task.FromResult(true); }
		public Task<RobloxDiscoveryRunDto?> ReadAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
		public Task<PagedResult<RobloxDiscoveryRunSummaryDto>> ListAsync(PageQuery query, CancellationToken ct) => throw new NotSupportedException();
	}
}
