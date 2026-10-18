using Roblox.Trends.Adapters.Roblox;
using System.Globalization;

namespace Roblox.Trends.Infrastructure.Sources;

public sealed class RobloxChartsRateLimitHandler(RobloxChartsThrottleState state, TimeProvider timeProvider)
	: DelegatingHandler
{
	private static readonly TimeSpan s_maximumDiscoveryWait = TimeSpan.FromSeconds(5);
	protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		await state.Gate.WaitAsync(cancellationToken);
		try
		{
			while (true)
			{
				var delay = state.NextAllowedUtc - timeProvider.GetUtcNow();
				if (delay <= TimeSpan.Zero) break;
				// Do not spend a 30-second chart request timeout waiting for a known 429 reset.
				// No network request is sent; the adapter records rate_limited rather than provider_timeout.
				if (delay > s_maximumDiscoveryWait
					&& request.Options.TryGetValue(RobloxChartsRequestOptions.FailFastOnLongRateLimit, out bool failFast) && failFast)
				{
					throw new RobloxChartsRateLimitDeferredException();
				}
				// Task.Delay has a finite timer range. Long server deadlines remain intact across chunks.
				await Task.Delay(delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay, timeProvider, cancellationToken);
			}
			cancellationToken.ThrowIfCancellationRequested();
			state.Defer(TimeSpan.FromSeconds(1.5));
			var response = await base.SendAsync(request, cancellationToken);
			if (ReadNumber(response, "x-ratelimit-remaining") is <= 1
				&& ReadNumber(response, "x-ratelimit-reset") is { } reset && reset > 0)
				state.Defer(Seconds(reset));
			if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
			{
				var retry = response.Headers.RetryAfter;
				if (retry?.Delta is { } delta) state.Defer(delta);
				else if (retry?.Date is { } date) state.Defer(date - timeProvider.GetUtcNow());
			}
			return response;
		}
		finally { state.Gate.Release(); }
	}

	private static double? ReadNumber(HttpResponseMessage response, string name)
	{
		if (!response.Headers.TryGetValues(name, out var values)) return null;
		var first = values.FirstOrDefault()?.Split(',', ';')[0];
		return double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
			&& double.IsFinite(value) ? value : null;
	}

	private static TimeSpan Seconds(double value) =>
		value >= TimeSpan.MaxValue.TotalSeconds ? TimeSpan.MaxValue : TimeSpan.FromSeconds(value);
}
