using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Adapters.GoogleTrends;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Adapters.TikTok;
using Roblox.Trends.Adapters.Wordstat;
using Roblox.Trends.Adapters.YouTube;
using Roblox.Trends.Application.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class SourceAdapterTests
{
	private const string ValidPayload = """
		{"data":[{"id":1,"rootPlaceId":10,"name":"Example","creator":{"name":"Developer"},
		"created":"2026-01-01T12:00:00Z","updated":"2026-10-01T12:00:00Z",
		"visits":9007199254740993,"playing":123,"favoritedCount":11}]}
		""";
	private static readonly DateTimeOffset s_now = new(2026, 10, 17, 12, 0, 0, TimeSpan.Zero);

	[Fact]
	public async Task RobloxDiscoveryPreservesRealIdentityAndMetadataAsync()
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<SourceEntity> batch = await source.Adapter.DiscoverAsync(new(null, ["1"], 10, null), CancellationToken.None);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		SourceEntity game = Assert.Single(batch.Items);
		Assert.Equal("1", game.ExternalEntityId);
		Assert.Equal("game", game.EntityKind);
		Assert.Equal("Example", game.Name);
		Assert.Equal("Developer", game.DeveloperName);
		Assert.Equal(10L, game.RootPlaceId);
		Assert.Equal("https://www.roblox.com/games/10", game.Url);
		Assert.Equal(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), game.CreatedAtUtc);
		Assert.Equal(new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc), game.UpdatedAtUtc);
		Assert.Equal("thumbnails.roblox.com", source.LastRequestUri!.Host);
		Assert.Equal("/v1/games/icons", source.LastRequestUri.AbsolutePath);
		Assert.Contains("universeIds=1", source.LastRequestUri.Query);
	}

	[Fact]
	public async Task MetadataDatesWithoutAnExplicitOffsetDoNotAcquireTheMachinesTimezoneAsync()
	{
		using var source = new RobloxFixture(
			"{\"data\":[{\"id\":1,\"name\":\"Example\",\"created\":\"2026-01-01T12:00:00\",\"updated\":\"0001-01-01T00:00:00Z\"}]}");

		SourceBatch<SourceEntity> batch = await source.Adapter.DiscoverAsync(new(null, ["1"], 10, null), CancellationToken.None);

		SourceEntity game = Assert.Single(batch.Items);
		Assert.Null(game.CreatedAtUtc);
		Assert.Null(game.UpdatedAtUtc);
	}

	[Fact]
	public async Task RobloxCollectionPreservesCountsAndRecordsCurrentInstantWithoutInventingHistoryAsync()
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal("current_observations_only", batch.ReasonCode);
		Assert.Equal(3, batch.Items.Count);
		ObservationDto visits = Assert.Single(batch.Items, item => item.MetricKey == "visits");
		Assert.Equal(9007199254740993m, visits.Value);
		Assert.Equal("count", visits.UnitScale);
		ObservationDto ccu = Assert.Single(batch.Items, item => item.MetricKey == "ccu");
		Assert.Equal(123m, ccu.Value);
		Assert.Equal("concurrent_players", ccu.UnitScale);
		Assert.Equal(11m, Assert.Single(batch.Items, item => item.MetricKey == "favorites").Value);
		foreach (ObservationDto item in batch.Items)
		{
			Assert.Equal("roblox", item.SourceId);
			Assert.Equal("1", item.ExternalEntityId);
			Assert.Equal(s_now.UtcDateTime, item.WindowStartUtc);
			Assert.Equal(item.WindowStartUtc, item.WindowEndUtc);
			Assert.Equal(item.WindowEndUtc, item.ObservedAtUtc);
			Assert.Equal(item.ObservedAtUtc, item.CollectedAtUtc);
			Assert.Equal(DateTimeKind.Utc, item.ObservedAtUtc.Kind);
			Assert.Null(item.Region);
			Assert.Null(item.Language);
			Assert.Equal("observed", item.DataQuality);
			Assert.False(string.IsNullOrWhiteSpace(item.AdapterVersion));
			using var provenance = JsonDocument.Parse(item.Provenance);
			Assert.Equal(source.LastRequestUri!.AbsoluteUri, provenance.RootElement.GetProperty("url").GetString());
			Assert.Equal(item.Value, provenance.RootElement.GetProperty("actualValue").GetDecimal());
		}
		using var visitsProvenance = JsonDocument.Parse(visits.Provenance);
		Assert.Equal("cumulative", visitsProvenance.RootElement.GetProperty("measurement").GetString());
		Assert.DoesNotContain(batch.Items, item => item.MetricKey is "dau" or "retention" or "revenue" or "visits_delta_7d");
	}

	[Theory]
	[InlineData("{\"data\":[{\"id\":1,\"name\":\"Example\"}]}")]
	[InlineData("{\"data\":[{\"id\":1,\"name\":\"Example\",\"visits\":null,\"playing\":null}]}")]
	[InlineData("{\"data\":[{\"id\":1,\"name\":\"Example\",\"visits\":-1,\"playing\":\"0\",\"favoritedCount\":1.5}]}")]
	public async Task MissingOrInvalidMetricsNeverBecomeZeroObservationsAsync(string payload)
	{
		using var source = new RobloxFixture(payload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal("metrics_unavailable", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Fact]
	public async Task ExplicitZeroIsPreservedAsARealMeasurementAsync()
	{
		using var source = new RobloxFixture("{\"data\":[{\"id\":1,\"name\":\"Example\",\"playing\":0}]}");

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		ObservationDto observation = Assert.Single(batch.Items);
		Assert.Equal("ccu", observation.MetricKey);
		Assert.Equal(0m, observation.Value);
	}

	[Theory]
	[InlineData("{\"data\":[{\"id\":0,\"name\":\"[TITLE UNAVAILABLE]\",\"visits\":0,\"playing\":0,\"isContentRestricted\":true}]}")]
	[InlineData("{\"data\":[{\"id\":1,\"name\":\"Restricted\",\"visits\":0,\"isContentRestricted\":true}]}")]
	[InlineData("{\"data\":[{\"name\":\"Missing ID\",\"visits\":0}]}")]
	[InlineData("{\"data\":[{\"id\":1,\"visits\":0}]}")]
	[InlineData("{\"data\":[{\"id\":2,\"name\":\"Not requested\",\"visits\":0}]}")]
	[InlineData("{\"data\":null}")]
	[InlineData("{}")]
	[InlineData("null")]
	[InlineData("not json")]
	public async Task InvalidOrRedactedPayloadCannotProduceFabricatedObservationsAsync(string payload)
	{
		using var source = new RobloxFixture(payload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("invalid_source_response", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Theory]
	[InlineData("0")]
	[InlineData("-1")]
	[InlineData("abc")]
	[InlineData("1,2")]
	[InlineData("9223372036854775808")]
	public async Task InvalidUniverseIdsAreRejectedBeforeAnyHttpRequestAsync(string id)
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection([id]), CancellationToken.None);
		SourceBatch<SourceEntity> discovery = await source.Adapter.DiscoverAsync(new(null, [id], 10, null), CancellationToken.None);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("invalid_source_request", batch.ReasonCode);
		Assert.Equal(SourceAvailability.Unavailable, discovery.Availability);
		Assert.Empty(batch.Items);
		Assert.Equal(0, source.RequestCount);
	}

	[Fact]
	public async Task DuplicateUniverseIdsDoNotDuplicateRequestsOrObservationsAsync()
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(["1", "01", "1"]), CancellationToken.None);

		Assert.Equal(3, batch.Items.Count);
		Assert.Equal("?universeIds=1", source.LastRequestUri!.Query);
		Assert.Equal(1, source.RequestCount);
	}

	[Theory]
	[InlineData("obby")]
	[InlineData(null)]
	public async Task RobloxDiscoveryWithoutExplicitIdsReturnsManualWithoutHttpAsync(string? query)
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<SourceEntity> batch = await source.Adapter.DiscoverAsync(new(query, [], 10, null), CancellationToken.None);

		Assert.Equal(SourceAvailability.Manual, batch.Availability);
		Assert.Equal("explicit_universe_ids_required", batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Equal(0, source.RequestCount);
	}

	[Fact]
	public async Task GlobalMetricsAreNotMisrepresentedAsRegionalDataAsync()
	{
		using var source = new RobloxFixture(ValidPayload);

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection() with { Region = "US" }, CancellationToken.None);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("regional_metrics_not_supported", batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Equal(0, source.RequestCount);
	}

	[Fact]
	public async Task ATemporaryRateLimitCanBeRetriedWithinTheBudgetAsync()
	{
		int calls = 0;
		using var source = new RobloxFixture((_, _) => Task.FromResult(++calls == 1 ? RateLimited(TimeSpan.Zero) : JsonReply(ValidPayload)));

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Available, batch.Availability);
		Assert.Equal(3, batch.Items.Count);
		Assert.Equal(2, source.RequestCount);
	}

	[Fact]
	public async Task PersistentRateLimitStopsAfterThreeAttemptsAsync()
	{
		using var source = new RobloxFixture((_, _) => Task.FromResult(RateLimited(TimeSpan.Zero)));

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("rate_limited", batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Equal(3, source.RequestCount);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RetryAfterOutsideTheBudgetDoesNotTriggerAnEarlyRequestAsync(bool useDate)
	{
		using var source = new RobloxFixture((_, _) =>
		{
			HttpResponseMessage response = RateLimited(TimeSpan.FromMinutes(1));
			if (useDate)
			{
				response.Headers.RetryAfter = new RetryConditionHeaderValue(s_now.AddMinutes(1));
			}
			return Task.FromResult(response);
		});

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal("rate_limited", batch.ReasonCode);
		Assert.Equal(1, source.RequestCount);
	}

	[Theory]
	[InlineData(HttpStatusCode.Forbidden)]
	[InlineData(HttpStatusCode.Unauthorized)]
	public async Task AccessRestrictionsAreReturnedWithoutRetriesAsync(HttpStatusCode status)
	{
		using var source = new RobloxFixture((_, _) => Task.FromResult(new HttpResponseMessage(status)));

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal("source_access_denied", batch.ReasonCode);
		Assert.Empty(batch.Items);
		Assert.Equal(1, source.RequestCount);
	}

	[Fact]
	public async Task HttpTimeoutIsAnUnavailableBatchRatherThanAnEmptySuccessAsync()
	{
		using var source = new RobloxFixture((_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException("timeout")));

		SourceBatch<ObservationDto> batch = await source.Adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(SourceAvailability.Unavailable, batch.Availability);
		Assert.Equal("source_timeout", batch.ReasonCode);
		Assert.Empty(batch.Items);
	}

	[Fact]
	public async Task CallerCancellationPropagatesDuringAnHttpOperationAsync()
	{
		using var cancellation = new CancellationTokenSource();
		using var source = new RobloxFixture((_, token) =>
		{
			cancellation.Cancel();
			return Task.FromCanceled<HttpResponseMessage>(token);
		});

		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.Adapter.CollectAsync(Collection(), cancellation.Token));
		Assert.Equal(1, source.RequestCount);
	}

	[Theory]
	[InlineData("tiktok")]
	[InlineData("google_trends")]
	[InlineData("wordstat")]
	public async Task RestrictedSourcesExposeManualCapabilitiesWithoutFabricatingObservationsAsync(string sourceId)
	{
		ITrendSourceAdapter adapter = sourceId switch
		{
			"tiktok" => new TikTokSourceAdapter(),
			"google_trends" => new GoogleTrendsSourceAdapter(),
			_ => new WordstatSourceAdapter()
		};

		SourceBatch<SourceEntity> discovery = await adapter.DiscoverAsync(new("roblox", [], 10, null), CancellationToken.None);
		SourceBatch<ObservationDto> collection = await adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal(sourceId, adapter.SourceId);
		Assert.Equal(SourceAvailability.Manual, discovery.Availability);
		Assert.Equal(SourceAvailability.Manual, collection.Availability);
		Assert.Equal("permitted_automatic_access_not_configured", discovery.ReasonCode);
		Assert.Equal(discovery.ReasonCode, collection.ReasonCode);
		Assert.Empty(discovery.Items);
		Assert.Empty(collection.Items);
	}

	[Theory]
	[InlineData(null, "credentials_not_configured")]
	[InlineData("", "credentials_not_configured")]
	[InlineData("configured-test-key", "http_client_not_configured")]
	public async Task YouTubeWithoutAnInjectedClientDoesNotMakeHttpCallsAsync(string? apiKey, string expectedReason)
	{
		var adapter = new YouTubeSourceAdapter(apiKey);

		SourceBatch<SourceEntity> discovery = await adapter.DiscoverAsync(new("roblox", [], 10, null), CancellationToken.None);
		SourceBatch<ObservationDto> collection = await adapter.CollectAsync(Collection(), CancellationToken.None);

		Assert.Equal("youtube", adapter.SourceId);
		Assert.Equal(SourceAvailability.Unavailable, discovery.Availability);
		Assert.Equal(SourceAvailability.Unavailable, collection.Availability);
		Assert.Equal(expectedReason, discovery.ReasonCode);
		Assert.Equal(expectedReason, collection.ReasonCode);
		Assert.Empty(discovery.Items);
		Assert.Empty(collection.Items);
	}

	private static CollectionRequest Collection(IReadOnlyList<string>? ids = null) =>
		new(ids ?? ["1"], new ObservationWindow(s_now.UtcDateTime.AddDays(-7), s_now.UtcDateTime), null, null, null);

	private static HttpResponseMessage JsonReply(string payload) => new(HttpStatusCode.OK)
	{
		Content = new StringContent(payload, Encoding.UTF8, "application/json")
	};

	private static HttpResponseMessage RateLimited(TimeSpan delay)
	{
		var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
		response.Headers.RetryAfter = new RetryConditionHeaderValue(delay);
		return response;
	}

	private sealed class RobloxFixture : IDisposable
	{
		private readonly HttpClient _client;
		private readonly StubHandler _handler;

		public RobloxFixture(string payload) : this((_, _) => Task.FromResult(JsonReply(payload)))
		{
		}

		public RobloxFixture(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync)
		{
			_handler = new StubHandler(sendAsync);
			_client = new HttpClient(_handler);
			Adapter = new RobloxSourceAdapter(_client, new FixedTimeProvider());
		}

		public RobloxSourceAdapter Adapter { get; }
		public int RequestCount => _handler.RequestCount;
		public Uri? LastRequestUri => _handler.LastRequestUri;

		public void Dispose() => _client.Dispose();
	}

	private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> sendAsync) : HttpMessageHandler
	{
		public int RequestCount { get; private set; }
		public Uri? LastRequestUri { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			RequestCount++;
			LastRequestUri = request.RequestUri;
			return sendAsync(request, cancellationToken);
		}
	}

	private sealed class FixedTimeProvider : TimeProvider
	{
		public override DateTimeOffset GetUtcNow() => s_now;
	}
}
