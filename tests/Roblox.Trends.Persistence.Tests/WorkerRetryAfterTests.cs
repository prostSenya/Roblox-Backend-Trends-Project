extern alias worker;

using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Xunit;
using TrendWorker = worker::Roblox.Trends.Worker.TrendWorker;
using WorkerHeartbeatState = worker::Roblox.Trends.Worker.WorkerHeartbeatState;
using WorkerSettings = worker::Roblox.Trends.Worker.WorkerSettings;

namespace Roblox.Trends.Persistence.Tests;

public sealed class WorkerRetryAfterTests
{
	[Theory]
	[InlineData("youtube", false, false, 120)]
	[InlineData("youtube", true, false, 120)]
	[InlineData("youtube", false, true, 120)]
	[InlineData("youtube", true, true, 120)]
	[InlineData("roblox", false, false, 120)]
	[InlineData("roblox", true, false, 120)]
	[InlineData("roblox", false, true, 120)]
	[InlineData("roblox", true, true, 120)]
	[InlineData("youtube", false, false, 172800)]
	[InlineData("roblox", true, false, 172800)]
	public async Task ProviderCooldownSurvivesAdapterHandlerAndWorkerRetry(string sourceId, bool useDate, bool failAfterFirstRead, int cooldownSeconds)
	{
		var now = new DateTimeOffset(2026, 10, 20, 12, 0, 0, TimeSpan.Zero);
		var clock = new FixedClock(now);
		TimeSpan cooldown = TimeSpan.FromSeconds(cooldownSeconds);
		using var transport = new ThrottledProvider(sourceId, now, useDate, failAfterFirstRead, cooldown);
		using var client = new HttpClient(transport);
		ITrendSourceAdapter adapter = sourceId == "youtube"
			? new YouTubeSourceAdapter(client, clock, "fixture-key") : new RobloxSourceAdapter(client, clock);
		string payload = sourceId == "youtube"
			? JsonSerializer.Serialize(new ExternalCollectionJobPayload(sourceId, ["abcdefghijk"], null, 1), new JsonSerializerOptions(JsonSerializerDefaults.Web))
			: "{\"universeId\":123}";
		var lease = new JobLease(Guid.NewGuid(), sourceId == "youtube" ? "source_collection" : "collection", payload,
			sourceId, Guid.NewGuid(), now.UtcDateTime.AddMinutes(2), 1, null);
		var queue = new RecordingQueue(lease);
		var services = new ServiceCollection();
		services.AddSingleton<IJobQueue>(queue);
		services.AddSingleton(adapter);
		services.AddSingleton<TimeProvider>(clock);
		services.AddSingleton<IExternalCollectionStore, RejectingStore>();
		services.AddSingleton<IObservationStore, RejectingStore>();
		services.AddScoped<ExternalCollectionJobHandler>();
		services.AddScoped<CollectionJobHandler>();
		await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true });
		var settings = new WorkerSettings("collection", sourceId, TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5));
		using var workerInstance = new TrendWorker(provider.GetRequiredService<IServiceScopeFactory>(), settings,
			new WorkerHeartbeatState(clock), clock, NullLogger<TrendWorker>.Instance);
		await workerInstance.StartAsync(default);
		try
		{
			RetryOutcome outcome = await queue.Retried.Task.WaitAsync(TimeSpan.FromSeconds(10));
			if (cooldown > TimeSpan.FromDays(1))
			{
				Assert.Equal("source_retry_after_exceeds_job_budget", outcome.Code);
				Assert.False(outcome.Retryable);
			}
			else
			{
				Assert.Equal("rate_limited", outcome.Code);
				Assert.True(outcome.Retryable);
				Assert.True(outcome.Delay >= cooldown, $"Provider required {cooldown}, queue delay was {outcome.Delay}.");
			}
			Assert.Equal(failAfterFirstRead ? 2 : 1, transport.Calls - transport.ThumbnailCalls);
			Assert.Equal(0, transport.ThumbnailCalls);
		}
		finally
		{
			using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			await workerInstance.StopAsync(shutdown.Token);
		}
	}

	private sealed class FixedClock(DateTimeOffset now) : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => now;
	}

	private sealed class ThrottledProvider(string sourceId, DateTimeOffset now, bool useDate, bool failAfterFirstRead, TimeSpan cooldown) : HttpMessageHandler
	{
		public int Calls { get; private set; }
		public int ThumbnailCalls { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Calls++;
			if (request.RequestUri?.Host == "thumbnails.roblox.com")
			{
				ThumbnailCalls++;
			}
			if (failAfterFirstRead && Calls == 1)
			{
				string body = sourceId == "youtube"
					? "{\"items\":[{\"id\":\"abcdefghijk\",\"snippet\":{\"title\":\"Roblox video\",\"channelId\":\"channel\",\"publishedAt\":\"2026-10-19T12:00:00Z\"},\"statistics\":{\"viewCount\":\"10\"}}]}"
					: "{\"data\":[{\"id\":123,\"name\":\"Roblox game\",\"playing\":7}]}";
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
			}
			var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("{}") };
			response.Headers.RetryAfter = useDate ? new RetryConditionHeaderValue(now.Add(cooldown))
				: new RetryConditionHeaderValue(cooldown);
			return Task.FromResult(response);
		}
	}

	private sealed record RetryOutcome(string Code, bool Retryable, TimeSpan Delay);

	private sealed class RecordingQueue(JobLease lease) : IJobQueue
	{
		private int _claims;

		public TaskCompletionSource<RetryOutcome> Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

		public Task<JobLease?> ClaimAsync(string[] types, string? sourceId, string owner, TimeSpan duration, CancellationToken cancellationToken) =>
			Task.FromResult(Interlocked.Increment(ref _claims) == 1 ? lease : null);
		public Task<bool> FailOrRetryAsync(Guid jobId, Guid token, string code, bool retryable, TimeSpan delay, CancellationToken cancellationToken)
		{
			Retried.TrySetResult(new(code, retryable, delay));
			return Task.FromResult(true);
		}
		public Task<bool> RenewAsync(Guid jobId, Guid token, TimeSpan duration, string? checkpoint, CancellationToken cancellationToken) => Task.FromResult(true);
		public Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
		public Task<bool> CompleteAsync(Guid jobId, Guid token, Guid? resultId, CancellationToken cancellationToken) => throw new NotSupportedException();
	}

	private sealed class RejectingStore : IExternalCollectionStore, IObservationStore
	{
		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid token, string sourceId, IReadOnlyList<SourceEntity> entities,
			IReadOnlyList<ObservationDto> observations, CancellationToken cancellationToken) => throw new InvalidOperationException("Unavailable data must not be saved.");
		public Task<bool> SaveAndCompleteAsync(Guid jobId, Guid token, GameMetadata? game, IReadOnlyList<ObservationDto> observations,
			CancellationToken cancellationToken) => throw new InvalidOperationException("Unavailable data must not be saved.");
		public Task<IngestionResult> SaveAsync(GameMetadata? game, IReadOnlyList<ObservationDto> observations,
			CancellationToken cancellationToken) => throw new NotSupportedException();
	}
}
