using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class TrendOpportunityEndpoints
{
    public static IEndpointRouteBuilder MapTrendOpportunityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/roblox/opportunities", ReadAsync)
            .WithTags("Roblox research opportunities (experimental, read-only)")
            .Produces<TrendOpportunityReport>().ProducesValidationProblem().ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReadAsync(string? labelType, string? metric, int? days,
        int? historyDays, int? limit, IServiceProvider provider, CancellationToken cancellationToken)
    {
        string type = labelType ?? "mechanic";
        string selectedMetric = metric ?? "visits";
        int selectedDays = days ?? 3;
        int selectedHistoryDays = historyDays ?? TrendOpportunityPolicy.DefaultHistoryDays;
        int selectedLimit = limit ?? TrendOpportunityPolicy.DefaultResults;
        if (type is not ("mechanic" or "theme") || selectedMetric is not ("visits" or "ccu")
            || !GameGrowthPolicy.PeriodsInDays.Contains(selectedDays)
            || selectedHistoryDays is < 1 or > TrendLifecyclePolicy.MaximumHistoryDays
            || selectedLimit is < 1 or > TrendOpportunityPolicy.MaximumResults)
            return BackendHttpResults.Invalid("opportunities",
                "Use labelType=mechanic|theme, metric=visits|ccu, days=1|3|7, historyDays=1..45, limit=1..100.");

        var reader = provider.GetService<ITrendOpportunityReader>();
        return reader is null ? BackendHttpResults.Unavailable("trend_opportunity_reader_not_configured")
            : Results.Ok(await reader.ReadAsync(type, selectedMetric, selectedDays,
                selectedHistoryDays, selectedLimit, cancellationToken));
    }
}
