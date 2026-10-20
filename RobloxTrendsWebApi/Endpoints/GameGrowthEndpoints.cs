using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Api.Endpoints;

internal static class GameGrowthEndpoints
{
    public static IEndpointRouteBuilder MapGameGrowthEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/roblox/growth").WithTags("Roblox growth (retained observations)");
        api.MapGet("/games/{universeId:long}", ReportAsync).ProducesValidationProblem().ProducesProblem(503);
        api.MapGet("/games/{universeId:long}/history", HistoryAsync).ProducesValidationProblem().ProducesProblem(503);
        api.MapGet("/rankings", RankingsAsync).ProducesValidationProblem().ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReportAsync(long universeId, DateTime? asOfUtc,
        IServiceProvider provider, CancellationToken cancellationToken)
    {
        if (universeId <= 0) return BackendHttpResults.Invalid("universeId", "Universe ID must be positive.");
        DateTime at = asOfUtc ?? DateTime.UtcNow;
        if (!ValidAsOf(at)) return BackendHttpResults.Invalid("asOfUtc", "Use UTC time within the last 45 days, not in the future.");
        var reader = provider.GetService<IGameGrowthReader>();
        return reader is null ? BackendHttpResults.Unavailable("growth_reader_not_configured")
            : Results.Ok(await reader.GetAsync(universeId, at, cancellationToken));
    }

    private static async Task<IResult> HistoryAsync(long universeId, string? metric,
        DateTime? asOfUtc, DateTime? beforeObservedAtUtc, Guid? beforeId,
        int? limit, IServiceProvider provider, CancellationToken cancellationToken)
    {
        DateTime at = asOfUtc ?? DateTime.UtcNow;
        if (universeId <= 0 || metric is not ("ccu" or "visits") || !ValidAsOf(at)
            || limit is < 1 or > 100 || beforeObservedAtUtc.HasValue != beforeId.HasValue
            || (beforeObservedAtUtc.HasValue && (beforeObservedAtUtc.Value.Kind != DateTimeKind.Utc
                || beforeObservedAtUtc > at || beforeId == Guid.Empty)))
            return BackendHttpResults.Invalid("history", "Use valid universeId, metric=ccu|visits, UTC asOf, limit 1..100, and both cursor fields.");
        var reader = provider.GetService<IGameGrowthReader>();
        return reader is null ? BackendHttpResults.Unavailable("growth_reader_not_configured")
            : Results.Ok(await reader.HistoryAsync(universeId, metric, at, beforeObservedAtUtc, beforeId,
                limit ?? 50, cancellationToken));
    }

    private static async Task<IResult> RankingsAsync(string? metric, string? sortBy,
        int? days, int? page, int? pageSize, DateTime? asOfUtc,
        IServiceProvider provider, CancellationToken cancellationToken)
    {
        DateTime at = asOfUtc ?? DateTime.UtcNow;
        string sort = sortBy ?? "delta";
        string m = metric ?? "ccu";
        int d = days ?? 1;
        int p = page ?? 1;
        int size = pageSize ?? 25;
        if (m is not ("ccu" or "visits") || !GameGrowthPolicy.PeriodsInDays.Contains(d)
            || !ValidAsOf(at) || p is < 1 or > 100 || size is < 1 or > 50
            || (m == "ccu" && sort is not ("delta" or "percent" or "mean"))
            || (m == "visits" && sort is not ("delta" or "percent" or "visits_per_day" or "rate_change_percent")))
            return BackendHttpResults.Invalid("ranking", "Use metric=ccu|visits, days=1|3|7, page 1..100, pageSize 1..50, and a compatible sortBy.");
        var reader = provider.GetService<IGameGrowthReader>();
        return reader is null ? BackendHttpResults.Unavailable("growth_reader_not_configured")
            : Results.Ok(await reader.RankAsync(m, sort, d, at, p, size, cancellationToken));
    }

    private static bool ValidAsOf(DateTime value)
    {
        DateTime now = DateTime.UtcNow;
        return value.Kind == DateTimeKind.Utc && value >= now.AddDays(-45) && value <= now.AddMinutes(1);
    }
}
