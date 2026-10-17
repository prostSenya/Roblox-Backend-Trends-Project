using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class YouTubeAdapterTests
{
	private const string VideoId = "AbCdEfGhI_1";
	private const string OtherVideoId = "AbCdEfGhI_2";
	private const string FakeApiKey = "test-only-youtube-key";
	private const string ValidPayload = """
		{"items":[{"id":"AbCdEfGhI_1","snippet":{"title":"Roblox example","channelTitle":"Creator",
		"publishedAt":"2026-10-10T14:00:00+02:00","channelId":"UC_actual_channel"},"contentDetails":{"duration":"PT4M2S"},
		"statistics":{"viewCount":"9007199254740993","likeCount":"0","commentCount":"42"}}]}
		""";
	private static readonly DateTimeOffset s_now = new(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public async Task MissingCredentialsReturnUnavailableWithoutHttp(string? apiKey)
	{
		using var fixture = new AdapterFixture(ValidPayload, apiKey);

		SourceBatch<ObservationDto> collection = await fixture.Adapter.CollectAsync(Collection(), default);
		SourceBatch<SourceEntity> discovery = await fixture.Adapter.DiscoverAsync(new("roblox", [], 10, null), default);

		Assert.Equal(SourceAvailability.Unavailable, collection.Availability);
		Assert.Equal("credentials_not_configured", collection.ReasonCode);
		Assert.Equal(collection.ReasonCode, discovery.ReasonCode);
		Assert.Empty(collection.Items);
		Assert.Empty(discovery.Items);
		Assert.Empty(fixture.Requests);
	}

	[Fact]
	public async Task CollectionPreservesExactCountersAndZerosAsGlobalCurrentObservations()
	{
		using var fixture = new AdapterFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal("current_observations_only", batch.ReasonCode);
		Assert.Equal(3, batch.Items.Count);
		Assert.Equal(9007199254740993m, batch.Items.Single(item => item.MetricKey == "views").Value);
		Assert.Equal(0m, batch.Items.Single(item => item.MetricKey == "likes").Value);
		Assert.Equal(42m, batch.Items.Single(item => item.MetricKey == "comments").Value);
		RequestCapture request = Assert.Single(fixture.Requests);
		Assert.Equal("https", request.Uri.Scheme);
		Assert.Equal("www.googleapis.com", request.Uri.Host);
		Assert.Equal("/youtube/v3/videos", request.Uri.AbsolutePath);
		Assert.Equal("statistics,snippet,contentDetails", Query(request.Uri)["part"]);
		Assert.Equal(VideoId, Query(request.Uri)["id"]);
		Assert.False(Query(request.Uri).ContainsKey("maxResults"));
		Assert.DoesNotContain(FakeApiKey, request.Uri.AbsoluteUri);
		Assert.Equal(FakeApiKey, request.ApiKeyHeader);
		foreach (ObservationDto observation in batch.Items)
		{
			Assert.Equal("youtube", observation.SourceId);
			Assert.Equal(VideoId, observation.ExternalEntityId);
			Assert.Equal("video", observation.EntityKind);
			Assert.Equal("count", observation.UnitScale);
			Assert.Equal("observed", observation.DataQuality);
			Assert.Equal(s_now.UtcDateTime, observation.WindowStartUtc);
			Assert.Equal(observation.WindowStartUtc, observation.WindowEndUtc);
			Assert.Equal(observation.WindowEndUtc, observation.ObservedAtUtc);
			Assert.Equal(observation.ObservedAtUtc, observation.CollectedAtUtc);
			Assert.Null(observation.Region);
			Assert.Null(observation.Language);
			Assert.DoesNotContain(FakeApiKey, observation.Provenance);
			using JsonDocument provenance = JsonDocument.Parse(observation.Provenance);
			Assert.Equal("https://www.googleapis.com/youtube/v3/videos", provenance.RootElement.GetProperty("url").GetString());
			Assert.Equal(VideoId, provenance.RootElement.GetProperty("videoId").GetString());
			Assert.Equal(observation.Value, provenance.RootElement.GetProperty("actualValue").GetDecimal());
		}
	}

	[Theory]
	[InlineData("{}")]
	[InlineData("{\"viewCount\":null,\"likeCount\":\"-1\",\"commentCount\":\"1.5\"}")]
	[InlineData("{\"viewCount\":\"18446744073709551616\",\"likeCount\":\"1e2\",\"commentCount\":true}")]
	public async Task MissingOrInvalidCountsNeverBecomeFabricatedZeros(string statistics)
	{
		using var fixture = new AdapterFixture($"{{\"items\":[{{\"id\":\"{VideoId}\",\"snippet\":{{\"title\":\"Example\"}},\"statistics\":{statistics}}}]}}");

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal("metrics_unavailable", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Fact]
	public async Task LargestUnsignedCounterIsPreservedWithoutFloatingPointRounding()
	{
		using var fixture = new AdapterFixture($"{{\"items\":[{{\"id\":\"{VideoId}\",\"snippet\":{{\"title\":\"Example\"}},\"statistics\":{{\"viewCount\":\"18446744073709551615\"}}}}]}}");

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(18446744073709551615m, Assert.Single(batch.Items).Value);
	}

	[Fact]
	public async Task ExplicitDiscoveryUsesProviderIdentityMetadataAndUtcPublicationDate()
	{
		using var fixture = new AdapterFixture(ValidPayload);

		SourceBatch<SourceEntity> batch = await fixture.Adapter.DiscoverAsync(new(null, [VideoId], 10, null), default);

		SourceEntity video = Assert.Single(batch.Items);
		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal(VideoId, video.ExternalEntityId);
		Assert.Equal("video", video.EntityKind);
		Assert.Equal("Roblox example", video.Name);
		Assert.Equal("Creator", video.DeveloperName);
		Assert.Equal($"https://www.youtube.com/watch?v={VideoId}", video.Url);
		Assert.Equal(new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc), video.CreatedAtUtc);
		Assert.Null(video.RootPlaceId);
		Assert.Null(video.UpdatedAtUtc);
		Assert.Equal("UC_actual_channel", video.ChannelId);
		Assert.Equal(s_now.UtcDateTime, video.MetadataObservedAtUtc);
		Assert.Equal("https://www.googleapis.com/youtube/v3/videos#snippet", video.MetadataProvenance);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("invalid\nchannel")]
	public async Task InvalidOrMissingChannelDoesNotUseDisplayTitleAsIdentity(string? channelId)
	{
		string payload = JsonSerializer.Serialize(new { items = new[] { new { id = VideoId,
			snippet = new { title = "Example", channelTitle = "Display title", channelId, publishedAt = "invalid-date" } } } });
		using var fixture = new AdapterFixture(payload);
		SourceEntity entity = Assert.Single((await fixture.Adapter.DiscoverAsync(new(null, [VideoId], 1, null), default)).Items);
		Assert.Null(entity.ChannelId);
		Assert.Null(entity.CreatedAtUtc);
		Assert.Equal("Display title", entity.DeveloperName);
		Assert.Equal(s_now.UtcDateTime, entity.MetadataObservedAtUtc);
	}

	[Fact]
	public async Task SearchMetadataPreservesSearchOriginAndPublicationInsteadOfPretendingVideosRequest()
	{
		using var fixture = new AdapterFixture(SearchPayload(VideoId, ""));
		SourceEntity entity = Assert.Single((await fixture.Adapter.DiscoverAsync(new("Roblox", [], 1, null), default)).Items);
		Assert.Equal("https://www.googleapis.com/youtube/v3/search#snippet", entity.MetadataProvenance);
		Assert.Equal(new DateTime(2026, 10, 10, 12, 0, 0, DateTimeKind.Utc), entity.CreatedAtUtc);
		Assert.Null(entity.ChannelId);
		Assert.Single(fixture.Requests);
	}

	[Fact]
	public async Task OverlongChannelIsUnknownAndFuturePublicationIsPreservedAsReported()
	{
		string payload = JsonSerializer.Serialize(new { items = new[] { new { id = VideoId,
			snippet = new { title = "Example", channelId = new string('a', 129), publishedAt = "2027-01-01T12:00:00Z" } } } });
		using var fixture = new AdapterFixture(payload);
		SourceEntity entity = Assert.Single((await fixture.Adapter.DiscoverAsync(new(null, [VideoId], 1, null), default)).Items);
		Assert.Null(entity.ChannelId);
		Assert.Equal(new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc), entity.CreatedAtUtc);
	}

	[Theory]
	[InlineData("1")]
	[InlineData("AbCdEfGhI_!")]
	[InlineData("AbCdEfGhI_12")]
	[InlineData("https://www.youtube.com/watch?v=AbCdEfGhI_1")]
	[InlineData("AbCdEfGhI_\n")]
	public async Task InvalidVideoIdsAreRejectedBeforeAnyRequest(string id)
	{
		using var fixture = new AdapterFixture(ValidPayload);

		SourceBatch<ObservationDto> collection = await fixture.Adapter.CollectAsync(Collection([id]), default);
		SourceBatch<SourceEntity> discovery = await fixture.Adapter.DiscoverAsync(new(null, [id], 10, null), default);

		Assert.Equal("invalid_source_request", collection.ReasonCode);
		Assert.Equal("invalid_source_request", discovery.ReasonCode);
		Assert.Empty(fixture.Requests);
	}

	[Theory]
	[InlineData("null")]
	[InlineData("{}")]
	[InlineData("not json")]
	[InlineData("{\"items\":null}")]
	[InlineData("{\"items\":[{\"id\":\"AbCdEfGhI_2\",\"snippet\":{\"title\":\"Foreign ID\"},\"statistics\":{\"viewCount\":\"0\"}}]}")]
	[InlineData("{\"items\":[{\"id\":\"AbCdEfGhI_1\",\"snippet\":{\"title\":\"Private video\"},\"statistics\":{\"viewCount\":\"0\"}}]}")]
	[InlineData("{\"items\":[{\"id\":\"AbCdEfGhI_1\",\"snippet\":{\"title\":\"Deleted video\"},\"statistics\":{\"viewCount\":\"0\"}}]}")]
	[InlineData("{\"items\":[{\"id\":\"AbCdEfGhI_1\",\"snippet\":{\"title\":\"Example\"},\"contentDetails\":{\"regionRestriction\":{\"allowed\":[]}},\"statistics\":{\"viewCount\":\"0\"}}]}")]
	public async Task InvalidRestrictedAndMismatchedResponsesCannotProduceFakeMetrics(string payload)
	{
		using var fixture = new AdapterFixture(payload);

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("invalid_source_response", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Fact]
	public async Task EmptyProviderResultIsExplicitAndContainsNoObservations()
	{
		using var fixture = new AdapterFixture("{\"items\":[]}");

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal("metrics_unavailable", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Fact]
	public async Task DiscoveryEscapesQueryAndPageTokenAndPreservesContinuation()
	{
		using var fixture = new AdapterFixture(SearchPayload(VideoId, "next-page"));

		SourceBatch<SourceEntity> batch = await fixture.Adapter.DiscoverAsync(new("roblox|obby & fun", [], 1, "first+page="), default);

		RequestCapture request = Assert.Single(fixture.Requests);
		Dictionary<string, string> query = Query(request.Uri);
		Assert.Equal("/youtube/v3/search", request.Uri.AbsolutePath);
		Assert.Equal("snippet", query["part"]);
		Assert.Equal("video", query["type"]);
		Assert.Equal("1", query["maxResults"]);
		Assert.Equal("roblox|obby & fun", query["q"]);
		Assert.Equal("first+page=", query["pageToken"]);
		Assert.Equal("next-page", batch.Checkpoint);
		Assert.Equal(VideoId, Assert.Single(batch.Items).ExternalEntityId);
		Assert.DoesNotContain(FakeApiKey, request.Uri.AbsoluteUri);
	}

	[Fact]
	public async Task SearchHasAtMostTwoPagesPerOperationAndReturnsTheRemainingCheckpoint()
	{
		using var fixture = new AdapterFixture((request, _) => Task.FromResult(JsonReply(Query(request.RequestUri!).ContainsKey("pageToken")
			? SearchPayload(OtherVideoId, "third-page") : SearchPayload(VideoId, "second-page"))));

		SourceBatch<SourceEntity> batch = await fixture.Adapter.DiscoverAsync(new("roblox", [], 100, null), default);

		Assert.Equal(2, batch.Items.Count);
		Assert.Equal(2, fixture.Requests.Count);
		Assert.Equal("third-page", batch.Checkpoint);
		Assert.All(fixture.Requests, request => Assert.Equal("50", Query(request.Uri)["maxResults"]));
	}

	[Fact]
	public async Task RepeatedProviderPageTokenDoesNotCreateAnEndlessDiscoveryLoop()
	{
		using var fixture = new AdapterFixture(SearchPayload(VideoId, "same-page"));

		SourceBatch<SourceEntity> batch = await fixture.Adapter.DiscoverAsync(new("roblox", [], 100, "same-page"), default);

		Assert.Equal("invalid_source_response", batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Single(fixture.Requests);
	}

	[Fact]
	public async Task RequestBoundsAreEnforcedBeforeHttp()
	{
		using var fixture = new AdapterFixture(ValidPayload);
		DiscoveryRequest[] requests = [
			new(new string('x', 257), [], 1, null), new("roblox", [], 101, null), new("roblox", [], 0, null),
			new("roblox", [VideoId], 1, null), new("roblox", [], 1, new string('x', 2049)), new("roblox\n", [], 1, null)
		];

		foreach (DiscoveryRequest request in requests)
		{
			Assert.Equal("invalid_source_request", (await fixture.Adapter.DiscoverAsync(request, default)).ReasonCode);
		}
		Assert.Equal("invalid_source_request", (await fixture.Adapter.CollectAsync(Collection(Enumerable.Repeat(VideoId, 101).ToArray()), default)).ReasonCode);
		Assert.Empty(fixture.Requests);
	}

	[Fact]
	public async Task CollectionBatchesAtFiftyAndDeduplicatesIds()
	{
		using var fixture = new AdapterFixture((request, _) =>
		{
			string[] ids = Query(request.RequestUri!)["id"].Split(',');
			string json = JsonSerializer.Serialize(new { items = ids.Select(id => new { id, snippet = new { title = "Example" }, statistics = new { viewCount = "1" } }) });
			return Task.FromResult(JsonReply(json));
		});
		string[] ids = Enumerable.Range(1, 99).Select(id => id.ToString("D11")).Append("00000000001").ToArray();

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(ids), default);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal(99, batch.Items.Count);
		Assert.Equal(2, fixture.Requests.Count);
		Assert.Equal(99, batch.Items.Select(item => item.ExternalEntityId).Distinct().Count());
		Assert.All(fixture.Requests, request => Assert.InRange(Query(request.Uri)["id"].Split(',').Length, 1, 50));
	}

	[Theory]
	[InlineData("US", null)]
	[InlineData(null, "en")]
	public async Task GlobalCountersAreNeverPresentedAsRegionalOrLanguageMeasurements(string? region, string? language)
	{
		using var fixture = new AdapterFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection() with { Region = region, Language = language }, default);

		Assert.Equal("regional_metrics_not_supported", batch.ReasonCode);
		Assert.Empty(fixture.Requests);
	}

	[Theory]
	[InlineData(HttpStatusCode.TooManyRequests)]
	[InlineData(HttpStatusCode.ServiceUnavailable)]
	public async Task TransientFailuresCanRecoverWithinThreeAttempts(HttpStatusCode status)
	{
		int calls = 0;
		using var fixture = new AdapterFixture((_, _) => Task.FromResult(++calls == 1 ? RetryResponse(status, TimeSpan.Zero) : JsonReply(ValidPayload)));

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal(2, fixture.Requests.Count);
	}

	[Theory]
	[InlineData(HttpStatusCode.TooManyRequests, "rate_limited")]
	[InlineData(HttpStatusCode.ServiceUnavailable, "source_temporarily_unavailable")]
	public async Task PersistentTransientFailuresStopAtThreeAttempts(HttpStatusCode status, string reason)
	{
		using var fixture = new AdapterFixture((_, _) => Task.FromResult(RetryResponse(status, TimeSpan.Zero)));

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(reason, batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Equal(3, fixture.Requests.Count);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RetryAfterBeyondTheBudgetNeverTriggersAnEarlyRequest(bool useDate)
	{
		using var fixture = new AdapterFixture((_, _) =>
		{
			HttpResponseMessage response = RetryResponse(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(1));
			if (useDate)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(s_now.AddMinutes(1));
			}
			return Task.FromResult(response);
		});

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal("rate_limited", batch.ReasonCode);
		Assert.Single(fixture.Requests);
	}

	[Theory]
	[InlineData("quotaExceeded", "quota_exceeded")]
	[InlineData("dailyLimitExceeded", "quota_exceeded")]
	[InlineData("forbidden", "source_access_denied")]
	public async Task PermanentForbiddenResponsesExposeOnlySafeCodesWithoutRetry(string providerReason, string expected)
	{
		using var fixture = new AdapterFixture((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)
		{
			Content = new StringContent($"{{\"error\":{{\"message\":\"{FakeApiKey}\",\"errors\":[{{\"reason\":\"{providerReason}\"}}]}}}}")
		}));

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal(expected, batch.ReasonCode);
		Assert.DoesNotContain(FakeApiKey, batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Single(fixture.Requests);
	}

	[Fact]
	public async Task HttpTimeoutRetriesAreBoundedAndReturnUnavailable()
	{
		using var fixture = new AdapterFixture((_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException("timeout")));

		SourceBatch<ObservationDto> batch = await fixture.Adapter.CollectAsync(Collection(), default);

		Assert.Equal("source_timeout", batch.ReasonCode);
		Assert.Equal(3, fixture.Requests.Count);
	}

	[Fact]
	public async Task CallerCancellationPropagatesDuringHttpWithoutRetry()
	{
		using var cancellation = new CancellationTokenSource();
		using var fixture = new AdapterFixture((_, token) =>
		{
			cancellation.Cancel();
			return Task.FromCanceled<HttpResponseMessage>(token);
		});

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Adapter.CollectAsync(Collection(), cancellation.Token));

		Assert.Single(fixture.Requests);
	}

	[Fact]
	public async Task CancelledCallerDoesNotSpendAnyRequest()
	{
		using var fixture = new AdapterFixture(ValidPayload);
		using var cancellation = new CancellationTokenSource();
		cancellation.Cancel();

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Adapter.DiscoverAsync(new("roblox", [], 10, null), cancellation.Token));

		Assert.Empty(fixture.Requests);
	}

	[Theory]
	[InlineData(null, "unavailable", "credentials_not_configured")]
	[InlineData(FakeApiKey, "available", "explicit_video_ids_and_search_current_observations")]
	public void ProductionCapabilitiesAndTypedClientFollowConfiguration(string? apiKey, string availability, string reason)
	{
		IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Sources:YouTube:ApiKey"] = apiKey }).Build();
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddTrendSources(configuration);
		using ServiceProvider provider = services.BuildServiceProvider();
		using IServiceScope scope = provider.CreateScope();

		SourceCapabilityDto capability = SourceRegistration.GetCapabilities(configuration).Single(item => item.SourceId == "youtube");
		YouTubeSourceAdapter adapter = Assert.IsType<YouTubeSourceAdapter>(scope.ServiceProvider.GetServices<ITrendSourceAdapter>().Single(item => item.SourceId == "youtube"));

		Assert.Equal(availability, capability.Availability);
		Assert.Equal(reason, capability.ReasonCode);
		Assert.Equal("youtube", adapter.SourceId);
	}

	private static CollectionRequest Collection(IReadOnlyList<string>? ids = null) => new(ids ?? [VideoId],
		new ObservationWindow(s_now.UtcDateTime.AddDays(-7), s_now.UtcDateTime), null, null, null);

	private static string SearchPayload(string id, string nextPage) => JsonSerializer.Serialize(new
	{
		items = new[] { new { id = new { kind = "youtube#video", videoId = id }, snippet = new { title = "Roblox example", channelTitle = "Creator", publishedAt = "2026-10-10T12:00:00Z" } } },
		nextPageToken = nextPage
	});

	private static Dictionary<string, string> Query(Uri uri) => uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
		.Select(pair => pair.Split('=', 2)).ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));

	private static HttpResponseMessage JsonReply(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

	private static HttpResponseMessage RetryResponse(HttpStatusCode status, TimeSpan delay)
	{
		var response = new HttpResponseMessage(status);
		response.Headers.RetryAfter = new RetryConditionHeaderValue(delay);
		return response;
	}

	private sealed class AdapterFixture : IDisposable
	{
		private readonly HttpClient _client;
		private readonly StubHandler _handler;

		public AdapterFixture(string payload, string? apiKey = FakeApiKey) : this((_, _) => Task.FromResult(JsonReply(payload)), apiKey)
		{
		}

		public AdapterFixture(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync, string? apiKey = FakeApiKey)
		{
			_handler = new StubHandler(sendAsync);
			_client = new HttpClient(_handler);
			Adapter = new YouTubeSourceAdapter(_client, new FixedTimeProvider(), apiKey);
		}

		public YouTubeSourceAdapter Adapter { get; }
		public IReadOnlyList<RequestCapture> Requests => _handler.Requests;
		public void Dispose() => _client.Dispose();
	}

	private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
	{
		public List<RequestCapture> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			Requests.Add(new RequestCapture(request.RequestUri!, request.Headers.GetValues("X-Goog-Api-Key").Single()));
			return sendAsync(request, cancellationToken);
		}
	}

	private sealed class FixedTimeProvider : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => s_now;
	}

	private sealed record RequestCapture(Uri Uri, string ApiKeyHeader);
}
