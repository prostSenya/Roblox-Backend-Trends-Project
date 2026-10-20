using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class TrendLifecycleEndpoints
{
    public static IEndpointRouteBuilder MapTrendLifecycleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/roblox/trend-lifecycle", ReadAsync)
            .WithTags("Roblox trend lifecycle (captured, experimental)")
            .Produces<TrendLifecycleReport>().ProducesValidationProblem().ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReadAsync(string? labelType, string? metric, int? days,
        int? historyDays, IServiceProvider provider, CancellationToken cancellationToken)
    {
        string type = labelType ?? "mechanic";
        string selectedMetric = metric ?? "visits";
        int windowDays = days ?? 3;
        int history = historyDays ?? 30;
        if (type is not ("mechanic" or "theme") || selectedMetric is not ("visits" or "ccu")
            || !GameGrowthPolicy.PeriodsInDays.Contains(windowDays)
            || history is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays)
            return BackendHttpResults.Invalid("trendLifecycle",
                "Use labelType=mechanic|theme, metric=visits|ccu, days=1|3|7, historyDays=1..45.");
        var store = provider.GetService<ITrendLifecycleStore>();
        return store is null ? BackendHttpResults.Unavailable("trend_lifecycle_store_not_configured")
            : Results.Ok(await store.ReadAsync(type, selectedMetric, windowDays, history, cancellationToken));
    }
}
