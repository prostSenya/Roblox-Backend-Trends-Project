extern alias worker;

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.GoogleDrive;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class GoogleDriveWorkerRetryAfterTests
{
	[Theory]
	[InlineData(429, "120", 120)]
	[InlineData(503, "Wed, 21 Oct 2026 12:02:00 GMT", 120)]
	[InlineData(503, "invalid", 10)]
	[InlineData(429, "0", 10)]
	[InlineData(429, "86400", 86400)]
	[InlineData(503, "172800", -1)]
	[InlineData(429, "Fri, 23 Oct 2026 12:00:00 GMT", -1)]
	[InlineData(429, "99999999999999999999999999999999", -1)]
	public async Task ExportCooldownSurvivesTheHandlerAndWorkerWithoutChangingCheckpoint(int status, string header, int expectedDelaySeconds)
	{
		var clock = new FixedClock();
		Guid reportId = Guid.NewGuid();
		const string Checkpoint = "{\"fileId\":\"reserved_file\"}";
		var lease = new JobLease(Guid.NewGuid(), "export", $"{{\"reportId\":\"{reportId}\",\"format\":\"json\"}}", "google_drive",
			Guid.NewGuid(), clock.GetUtcNow().UtcDateTime.AddMinutes(2), 1, Checkpoint);
		var queue = new RecordingQueue(lease);
		using var transport = new CooldownReply((HttpStatusCode)status, header);
		using var http = new HttpClient(transport);
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		services.AddSingleton<TimeProvider>(clock);
		services.AddSingleton<ISnapshotStore>(new SnapshotStore(reportId, clock));
		services.AddSingleton<IExportCompletionStore, RejectingCompletion>();
		services.AddSingleton(new GoogleDriveClient(http, Options.Create(new GoogleDriveOptions { AccessToken = "fixture-token" }), clock));
		services.AddScoped<GoogleDriveExportHandler>();
		await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		var settings = new WorkerSettings("export", "google_drive", TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));
		using var instance = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(), settings,
			new WorkerHeartbeatState(clock), clock, NullLogger<TrendWorker>.Instance);
		await instance.StartAsync(default);
		try
		{
			RetryOutcome outcome = await queue.Retried.Task.WaitAsync(TimeSpan.FromSeconds(10));
			Assert.Equal(expectedDelaySeconds >= 0, outcome.Retryable);
			Assert.Equal(expectedDelaySeconds < 0 ? "source_retry_after_exceeds_job_budget"
				: status == 429 ? "google_drive_rate_limited" : "google_drive_unavailable", outcome.Code);
			if (expectedDelaySeconds >= 0) Assert.Equal(TimeSpan.FromSeconds(expectedDelaySeconds), outcome.Delay);
			Assert.Equal(1, transport.Calls);
			Assert.Equal(Checkpoint, queue.Checkpoint);
		}
		finally
		{
			using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			await instance.StopAsync(shutdown.Token);
		}
	}

	private sealed class FixedClock : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => new(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);
	}

	private sealed class CooldownReply(HttpStatusCode status, string header) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Calls++;
			Assert.Equal(HttpMethod.Post, request.Method);
			var response = new HttpResponseMessage(status);
			response.Headers.TryAddWithoutValidation("Retry-After", header);
			return Task.FromResult(response);
		}
	}

	private sealed record RetryOutcome(string Code, bool Retryable, TimeSpan Delay);

	private sealed class RecordingQueue(JobLease lease) : IJobQueue
	{
		private int _claims;
		public string? Checkpoint { get; private set; }
		public TaskCompletionSource<RetryOutcome> Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
		public Task<JobLease?> ClaimAsync(string[] types, string? sourceId, string owner, TimeSpan duration, CancellationToken cancellationToken) =>
			Task.FromResult(Interlocked.Increment(ref _claims) == 1 ? lease : null);
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid token, string code, bool retryable, TimeSpan delay, CancellationToken cancellationToken)
		{
			Retried.TrySetResult(new(code, retryable, delay));
			return Task.FromResult(true);
		}
		public Task<bool> RenewAsync(Guid jobId, Guid token, TimeSpan duration, string? checkpoint, CancellationToken cancellationToken)
		{
			if (checkpoint is not null) Checkpoint = checkpoint;
			return Task.FromResult(true);
		}
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid jobId, Guid token, Guid? resultId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}

	private sealed class SnapshotStore(Guid reportId, TimeProvider clock) : ISnapshotStore
	{
		public Task<AnalysisSnapshotDto?> ReadAsync(Guid id, CancellationToken cancellationToken)
		{
			Assert.Equal(reportId, id);
			DateTime now = clock.GetUtcNow().UtcDateTime;
			return Task.FromResult<AnalysisSnapshotDto?>(new(reportId, "retry-fixture", now, now.AddDays(-7), now, [], null));
		}
		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid token, AnalysisSnapshotDto snapshot, DateTime expiry, string inputs, CancellationToken cancellationToken) =>
			throw new NotSupportedException();
	}

	private sealed class RejectingCompletion : IExportCompletionStore
	{
		public Task<bool> CompleteAsync(JobLease lease, Guid reportId, string fileUrl, CancellationToken cancellationToken) =>
			throw new InvalidOperationException("A failed upload must not be marked complete.");
	}
}
