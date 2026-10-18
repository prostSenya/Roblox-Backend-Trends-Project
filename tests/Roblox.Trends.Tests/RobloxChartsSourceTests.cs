using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Contracts;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxChartsSourceTests
{
	[Fact]
	public async Task PreservesMembershipPositionsAndUsesOneAnonymousGlobalSessionAsync()
	{
		var requests = new List<Uri>();
		using var client = Client((request, _) =>
		{
			requests.Add(request.RequestUri!);
			Assert.Null(request.Headers.Authorization);
			Assert.False(request.Headers.Contains("Cookie"));
			return Task.FromResult(Json(Chart(Sort(request), [Game(2), Game(1)])));
		});
		Guid id = Guid.NewGuid();
		RobloxDiscoveryRunDto run = await new RobloxChartsSourceAdapter(client, TimeProvider.System).DiscoverAsync(id, default);
		Assert.Equal(id, run.Id);
		Assert.Equal("completed", run.Status);
		Assert.Equal(new long[] { 1, 2 }, run.UniverseIds);
		Assert.Equal(2, run.Charts.Count);
		Assert.All(run.Charts, chart =>
		{
			Assert.Equal("returned_slice_no_pagination", chart.Coverage);
			Assert.Equal(1, chart.PageCount);
			Assert.False(chart.CanConfirmAbsence);
			Assert.Equal(2, chart.Games[0].UniverseId);
			Assert.Equal(1, chart.Games[0].Position);
		});
		Assert.Equal(requests[0].Query.Split("sessionId=")[1], requests[1].Query.Split("sessionId=")[1]);
		Assert.All(requests, uri => Assert.Contains("country=all&device=all", uri.Query));
		Assert.Equal(DateTimeKind.Utc, run.StartedAtUtc.Kind);
	}

	[Fact]
	public async Task EmptyArrayIsValidBoundedSliceAndNextSortsTokenIsNotGamePaginationAsync()
	{
		using var client = Client((request, _) => Task.FromResult(Json(Chart(Sort(request), [], new { nextSortsPageToken = "sorts-only" }))));
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal("completed", run.Status);
		Assert.Empty(run.UniverseIds);
		Assert.All(run.Charts, chart => { Assert.Null(chart.ContinuationToken); Assert.False(chart.CanConfirmAbsence); });
	}

	[Theory]
	[InlineData("{", "invalid_json", 0)]
	[InlineData("[]", "sort_identity_mismatch", 0)]
	[InlineData("{\"sortId\":\"wrong\"}", "sort_identity_mismatch", 0)]
	[InlineData("{\"sortId\":\"top-trending\",\"appliedFilters\":\"device=all,country=US\",\"games\":[]}", "context_mismatch", 0)]
	[InlineData("{\"sortId\":\"top-trending\",\"appliedFilters\":\"device=all,country=all,gender=restricted\",\"games\":[]}", "context_mismatch", 0)]
	[InlineData("{\"sortId\":\"top-trending\",\"appliedFilters\":\"device=all,country=all\"}", "games_missing_or_invalid", 0)]
	public async Task InvalidResponsesDoNotBecomeEmptySuccessAsync(string body, string reason, int pages)
	{
		using var client = Client((_, _) => Task.FromResult(Json(body)));
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal("unavailable", run.Status);
		Assert.Equal(reason, run.Charts[0].ReasonCode);
		Assert.Equal(pages, run.Charts[0].PageCount);
		Assert.Empty(run.UniverseIds);
	}

	[Fact]
	public async Task DuplicatesMalformedRowsAndInvalidOptionalValuesKeepValidPositionsAsync()
	{
		object[] games = [Game(4), Game(4), new { universeId = -1, name = "bad" }, new { universeId = 7, name = "seven", playerCount = "bad" }];
		using var client = Client((request, _) => Task.FromResult(Json(Chart(Sort(request), games))));
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal("partial", run.Status);
		Assert.Equal(new long[] { 4, 7 }, run.UniverseIds);
		Assert.All(run.Charts, chart =>
		{
			Assert.Equal("bounded_partial", chart.Coverage);
			Assert.Equal(4, chart.Games[1].Position);
			Assert.Null(chart.Games[1].PlayerCount);
		});
	}

	[Theory]
	[InlineData("nextPageToken")]
	[InlineData("nextPageCursor")]
	[InlineData("continuationToken")]
	public async Task ContinuationIsRecordedWithoutInventingPagesAsync(string key)
	{
		using var client = Client((request, _) => Task.FromResult(Json(JsonSerializer.Serialize(new Dictionary<string, object>
		{
			["sortId"] = Sort(request), ["appliedFilters"] = "device=all,country=all", ["games"] = new[] { Game(1) }, [key] = new string('x', 600)
		}))));
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.All(run.Charts, chart =>
		{
			Assert.Equal("partial", chart.Status);
			Assert.Equal("continuation_not_supported", chart.ReasonCode);
			Assert.Equal(512, chart.ContinuationToken!.Length);
			Assert.Equal(1, chart.PageCount);
		});
	}

	[Fact]
	public async Task GameCapIsExplicitAsync()
	{
		using var client = Client((request, _) => Task.FromResult(Json(Chart(Sort(request), Enumerable.Range(1, 1001).Select(id => Game(id)).ToArray()))));
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.All(run.Charts, chart => { Assert.Equal(1000, chart.Games.Count); Assert.Equal("game_limit_reached", chart.ReasonCode); });
	}

	[Fact]
	public async Task OversizedBodyIsBoundedAsync()
	{
		using var client = Client((_, _) => Task.FromResult(Json(new string(' ', 4 * 1024 * 1024 + 1))));
		Assert.All((await RunAsync(client)).Charts, chart => Assert.Equal("response_too_large", chart.ReasonCode));
	}

	[Fact]
	public async Task LongRetryAfterIsNotShortenedAndOtherChartSurvivesAsync()
	{
		int attempts = 0;
		using var client = Client((request, _) =>
		{
			attempts++;
			if (Sort(request) != "top-trending") return Task.FromResult(Json(Chart(Sort(request), [Game(2)])));
			var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
			response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
			return Task.FromResult(response);
		});
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal(2, attempts);
		Assert.Equal("partial", run.Status);
		Assert.Equal("rate_limited", run.Charts[0].ReasonCode);
		Assert.Equal(new long[] { 2 }, run.UniverseIds);
	}

	[Fact]
	public async Task SharedThrottleClassifiesSecondChartAsRateLimitedWithoutWaitingForProviderTimeout()
	{
		var state = new RobloxChartsThrottleState(TimeProvider.System);
		int requests = 0;
		using var client = new HttpClient(new RobloxChartsRateLimitHandler(state, TimeProvider.System)
		{
			InnerHandler = new Handler((_, _) =>
			{
				requests++;
				var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
				response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60));
				return Task.FromResult(response);
			})
		});
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal("unavailable", run.Status);
		Assert.All(run.Charts, chart => Assert.Equal("rate_limited", chart.ReasonCode));
		Assert.Equal(1, requests);
	}

	[Theory]
	[InlineData(429)]
	[InlineData(503)]
	public async Task TransientFailureRetriesAndSucceedsAsync(int status)
	{
		int attempts = 0;
		using var client = Client((request, _) =>
		{
			attempts++;
			var response = attempts == 1 ? new HttpResponseMessage((HttpStatusCode)status) : Json(Chart(Sort(request), [Game(1)]));
			if (attempts == 1) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
			return Task.FromResult(response);
		});
		Assert.Equal("completed", (await RunAsync(client)).Status);
		Assert.Equal(3, attempts);
	}

	[Theory]
	[InlineData(403)]
	[InlineData(302)]
	public async Task PermanentFailureIsNotRetriedAsync(int status)
	{
		int attempts = 0;
		using var client = Client((_, _) => { attempts++; return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)); });
		Assert.Equal("unavailable", (await RunAsync(client)).Status);
		Assert.Equal(2, attempts);
	}

	[Fact]
	public async Task RetryBudgetIsFiniteAsync()
	{
		int attempts = 0;
		using var client = Client((_, _) =>
		{
			attempts++;
			var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
			response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
			return Task.FromResult(response);
		});
		Assert.Equal("unavailable", (await RunAsync(client)).Status);
		Assert.Equal(6, attempts);
	}

	[Fact]
	public async Task CallerCancellationPropagatesAsync()
	{
		using var cancellation = new CancellationTokenSource();
		using var client = Client((_, token) => { cancellation.Cancel(); token.ThrowIfCancellationRequested(); throw new InvalidOperationException(); });
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new RobloxChartsSourceAdapter(client, TimeProvider.System).DiscoverAsync(Guid.NewGuid(), cancellation.Token));
	}

	[Fact]
	public async Task TimeoutAndNetworkFailureProduceUnavailableEvidenceAsync()
	{
		using var client = Client((request, _) => Sort(request) == "top-trending" ? throw new OperationCanceledException() : throw new HttpRequestException());
		RobloxDiscoveryRunDto run = await RunAsync(client);
		Assert.Equal("provider_timeout", run.Charts[0].ReasonCode);
		Assert.Equal("provider_network_error", run.Charts[1].ReasonCode);
	}

	private static object Game(long id) => new { universeId = id, rootPlaceId = id + 100, name = $"Game {id}", playerCount = 0, totalUpVotes = 2, totalDownVotes = 1, genreL1 = "Adventure", isSponsored = false };
	private static string Chart(string sortId, object[] games, object? extra = null)
	{
		var payload = new Dictionary<string, object> { ["sortId"] = sortId, ["appliedFilters"] = "device=all,age=all,country=all", ["games"] = games };
		if (extra != null) foreach (JsonProperty property in JsonSerializer.SerializeToElement(extra).EnumerateObject()) payload[property.Name] = property.Value;
		return JsonSerializer.Serialize(payload);
	}
	private static string Sort(HttpRequestMessage request) => request.RequestUri!.Query.Contains("sortId=top-trending", StringComparison.Ordinal) ? "top-trending" : "up-and-coming";
	private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
	private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new Handler(send));
	private static Task<RobloxDiscoveryRunDto> RunAsync(HttpClient client) => new RobloxChartsSourceAdapter(client, TimeProvider.System).DiscoverAsync(Guid.NewGuid(), default);
	private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request, cancellationToken);
	}
}
