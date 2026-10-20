using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Endpoints;

public static class MonitoredGamesEndpoints
{
    public static IEndpointRouteBuilder MapMonitoredGamesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/monitoring/games", ReadAsync)
            .WithTags("Monitoring games (local read-only)")
            .Produces<MonitoredGamesPage>()
            .ProducesValidationProblem().ProducesProblem(410).ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReadAsync(string? source, string? search,
        string? mode, string? qualification, string? measurement, string? sortBy,
        int? limit, string? cursor, IServiceProvider services, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var reader = services.GetService<IMonitoredGamesReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitored_games_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try
        {
            var query = new MonitoredGamesQuery(source ?? "all", search, mode ?? "all",
                qualification ?? "all", measurement ?? "all", sortBy ?? "last_discovered",
                limit ?? 50, cursor);
            return Results.Ok(await reader.BrowseAsync(query, cancellationToken));
        }
        catch (MonitoredGamesCursorExpiredException)
        {
            return Results.Problem(statusCode: 410, title: "monitored_games_cursor_expired",
                detail: "Discard the cursor and restart the listing; a retained catalog page is time-limited.");
        }
        catch (ArgumentException)
        {
            return BackendHttpResults.Invalid("games", "Invalid games filter, sort or cursor. Limit 1..100.");
        }
    }
}
