using System.Globalization;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Adapters.Roblox;

namespace Roblox.Trends.Infrastructure.Sources;

/// <summary>
/// Optional database-backed, fail-closed egress gate shared by Charts and current-game HTTP calls.
/// HttpClientFactory handler scopes outlive ordinary request scopes; resolve the PG queue afresh per send.
/// A permit is charged BEFORE every attempt, including HTTP retries and error responses.
/// </summary>
public sealed class RobloxSharedBudgetHandler(IServiceScopeFactory scopes, IConfiguration configuration,
    TimeProvider timeProvider) : DelegatingHandler
{
    public const string RouteKey = "roblox-http-shared-v1";
    public const string ScopeKey = "all-workers";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.Scheme != Uri.UriSchemeHttps ||
            (request.RequestUri.Host != "games.roblox.com" && request.RequestUri.Host != "apis.roblox.com"
                && request.RequestUri.Host != "thumbnails.roblox.com"))
            throw new RobloxSharedBudgetDeferredException("unexpected_roblox_budget_host");

        var budget = SharedBudgetSettings.FromConfiguration(configuration);
        await using var scope = scopes.CreateAsyncScope();
        var queue = scope.ServiceProvider.GetRequiredService<IDiscoveryWorkQueue>();
        // Briefly wait for normal spacing between Charts pages / game-detail calls.
        // Never sit through a full provider cooldown, and never send without a permit.
        TimeSpan waited = TimeSpan.Zero;
        bool granted = false;
        DateTime? retryAt = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            DiscoveryPermit permit;
            try
            {
                permit = await queue.ReservePermitAsync(new DiscoveryRouteBudget(RouteKey, ScopeKey,
                    budget.RequestsPerMinute, TimeSpan.FromMinutes(1),
                    TimeSpan.FromMilliseconds(budget.MinimumIntervalMs)), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                throw new RobloxSharedBudgetDeferredException("shared_budget_unavailable", exception);
            }
            if (permit.Granted) { granted = true; break; }
            retryAt = permit.RetryAtUtc;
            TimeSpan delay = permit.RetryAtUtc - timeProvider.GetUtcNow().UtcDateTime;
            if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
            if (attempt == 2 || delay > TimeSpan.FromSeconds(5) - waited) break;
            await Task.Delay(delay, timeProvider, cancellationToken);
            waited += delay;
        }
        if (!granted) throw new RobloxSharedBudgetDeferredException("shared_rate_limited", retryAt);

        var response = await base.SendAsync(request, cancellationToken);
        TimeSpan? cooldown = RetryCooldown(response, timeProvider.GetUtcNow());
        if (cooldown is { } cooldownDelay && cooldownDelay > TimeSpan.Zero)
        {
            try { await queue.DeferRouteAsync(RouteKey, ScopeKey, cooldownDelay, cancellationToken); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { response.Dispose(); throw; }
            catch (Exception exception)
            {
                response.Dispose();
                throw new RobloxSharedBudgetDeferredException("shared_budget_unavailable", exception);
            }
        }
        return response;
    }

    public static TimeSpan? RetryCooldown(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = response.Headers.RetryAfter;
            var span = retry?.Delta ?? (retry?.Date - now) ?? TimeSpan.FromSeconds(30);
            return Limit(span);
        }
        if (response.Headers.TryGetValues("x-ratelimit-remaining", out var remaining) &&
            response.Headers.TryGetValues("x-ratelimit-reset", out var reset) &&
            double.TryParse(remaining.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var left) &&
            double.IsFinite(left) && left <= 1 &&
            double.TryParse(reset.FirstOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
            double.IsFinite(seconds) && seconds > 0)
            return Limit(TimeSpan.FromSeconds(Math.Min(seconds, 86400)));
        return null;
    }

    private static TimeSpan Limit(TimeSpan delay) => delay < TimeSpan.Zero ? TimeSpan.Zero :
        delay > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : delay;
}

/// <summary>Conservative coordination limits, NOT a claimed Roblox provider allowance.</summary>
public sealed record SharedBudgetSettings(int RequestsPerMinute, int MinimumIntervalMs)
{
    public static SharedBudgetSettings FromConfiguration(IConfiguration config)
    {
        int rpm = config.GetValue("Roblox:SharedBudget:RequestsPerMinute", 24);
        int interval = config.GetValue("Roblox:SharedBudget:MinimumIntervalMs", 2500);
        if (rpm is < 1 or > 120 || interval is < 1000 or > 60000)
            throw new ArgumentOutOfRangeException(nameof(config), "Invalid shared Roblox budget settings.");
        return new(rpm, interval);
    }
}
