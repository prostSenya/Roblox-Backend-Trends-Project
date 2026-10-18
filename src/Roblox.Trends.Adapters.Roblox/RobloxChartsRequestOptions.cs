using System.Net.Http;

namespace Roblox.Trends.Adapters.Roblox;

/// <summary>Options for bounded discovery requests. Other users of the throttler retain normal waiting semantics.</summary>
public static class RobloxChartsRequestOptions
{
	public static readonly HttpRequestOptionsKey<bool> FailFastOnLongRateLimit = new("RobloxCharts.FailFastOnLongRateLimit");
}

/// <summary>Raised before sending a bounded discovery request when the shared API budget is deferred.</summary>
public sealed class RobloxChartsRateLimitDeferredException : Exception
{
	public RobloxChartsRateLimitDeferredException() : base("Roblox Charts rate-limit window exceeds the discovery request's safe waiting budget.") { }
}
