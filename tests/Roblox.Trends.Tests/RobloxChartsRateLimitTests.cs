using System.Net;
using System.Net.Http.Headers;
using Roblox.Trends.Adapters.Roblox;
using Roblox.Trends.Infrastructure.Sources;
using Xunit;

namespace Roblox.Trends.Tests;

public sealed class RobloxChartsRateLimitTests
{
	[Fact]
	public async Task SeparateClientsShareMinimumStartInterval()
	{
		var state = new RobloxChartsThrottleState(TimeProvider.System);
		var times = new List<DateTimeOffset>();
		using var first = Client(state, TimeProvider.System, () => { times.Add(DateTimeOffset.UtcNow); return new(HttpStatusCode.OK); });
		using var second = Client(state, TimeProvider.System, () => { times.Add(DateTimeOffset.UtcNow); return new(HttpStatusCode.OK); });
		using var one = await first.GetAsync("https://example.test/one");
		using var two = await second.GetAsync("https://example.test/two");
		Assert.True(times[1] - times[0] >= TimeSpan.FromSeconds(1.4));
	}

	[Theory]
	[InlineData("0", "60")]
	[InlineData("1", "90")]
	public async Task RemainingBudgetDefersOtherClientsWithoutSending(string remaining, string reset)
	{
		var clock = new Clock();
		var state = new RobloxChartsThrottleState(clock);
		using var first = Client(state, clock, () =>
		{
			var response = new HttpResponseMessage(HttpStatusCode.OK);
			response.Headers.TryAddWithoutValidation("x-ratelimit-remaining", remaining);
			response.Headers.TryAddWithoutValidation("x-ratelimit-reset", reset);
			return response;
		});
		using var response = await first.GetAsync("https://example.test");
		clock.Advance(TimeSpan.FromSeconds(2));
		var sent = 0;
		using var second = Client(state, clock, () => { sent++; return new(HttpStatusCode.OK); });
		using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.GetAsync("https://example.test", cancellation.Token));
		Assert.Equal(0, sent);
		clock.Advance(TimeSpan.FromSeconds(100));
		using var success = await second.GetAsync("https://example.test");
		Assert.Equal(1, sent);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task RetryAfterIsSharedAndDoesNotResend(bool date)
	{
		var clock = new Clock();
		var state = new RobloxChartsThrottleState(clock);
		var count = 0;
		using var client = Client(state, clock, () =>
		{
			count++;
			var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
			response.Headers.RetryAfter = date ? new RetryConditionHeaderValue(clock.GetUtcNow().AddMinutes(2))
				: new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
			return response;
		});
		using var response = await client.GetAsync("https://example.test");
		Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
		Assert.Equal(1, count);
		clock.Advance(TimeSpan.FromSeconds(90));
		using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync("https://example.test", cancellation.Token));
		Assert.Equal(1, count);
		clock.Advance(TimeSpan.FromSeconds(31));
		using var next = await client.GetAsync("https://example.test");
		Assert.Equal(2, count);
	}

	[Fact]
	public async Task BoundedDiscoveryFailsFastOnLongKnownCooldownWithoutSending()
	{
		var clock = new Clock();
		var state = new RobloxChartsThrottleState(clock);
		var requests = 0;
		using var client = Client(state, clock, () =>
		{
			requests++;
			var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
			response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(1));
			return response;
		});
		using var first = await client.GetAsync("https://example.test");
		Assert.Equal(HttpStatusCode.TooManyRequests, first.StatusCode);
		using var request = new HttpRequestMessage(HttpMethod.Get, "https://example.test");
		request.Options.Set(RobloxChartsRequestOptions.FailFastOnLongRateLimit, true);
		await Assert.ThrowsAsync<RobloxChartsRateLimitDeferredException>(() => client.SendAsync(request));
		Assert.Equal(1, requests);
	}

	[Fact]
	public async Task FailedSendReleasesGateButPreservesPacing()
	{
		var clock = new Clock();
		var state = new RobloxChartsThrottleState(clock);
		using var failing = Client(state, clock, () => throw new HttpRequestException("failed"));
		await Assert.ThrowsAsync<HttpRequestException>(() => failing.GetAsync("https://example.test"));
		using var next = Client(state, clock, () => new(HttpStatusCode.OK));
		using var waiting = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.GetAsync("https://example.test", waiting.Token));
		clock.Advance(TimeSpan.FromSeconds(2));
		using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(2));
		using var response = await next.GetAsync("https://example.test", cancellation.Token);
		Assert.Equal(HttpStatusCode.OK, response.StatusCode);
	}

	private static HttpClient Client(RobloxChartsThrottleState state, TimeProvider clock, Func<HttpResponseMessage> send) =>
		new(new RobloxChartsRateLimitHandler(state, clock) { InnerHandler = new Transport(send) });

	private sealed class Transport(Func<HttpResponseMessage> send) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send());
	}

	private sealed class Clock : TimeProvider
	{
		private DateTimeOffset _now = new(2026, 10, 18, 0, 0, 0, TimeSpan.Zero);
		public override DateTimeOffset GetUtcNow() => _now;
		public void Advance(TimeSpan elapsed) => _now += elapsed;
	}
}
