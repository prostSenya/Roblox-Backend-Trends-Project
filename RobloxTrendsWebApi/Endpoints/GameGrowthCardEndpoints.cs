using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Growth;

namespace Roblox.Trends.Api.Endpoints;

/// <summary>Local-only composition endpoint for native clients; chart rendering stays in WinForms.</summary>
public static class GameGrowthCardEndpoints
{
    public static IEndpointRouteBuilder MapGameGrowthCardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/monitoring/games/{universeId:long}/growth-card", ReadAsync)
            .WithTags("Game growth card (local read-only)")
            .Produces<GameGrowthCard>()
            .ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReadAsync(long universeId, DateTime? asOfUtc,
        int? historyLimit, IServiceProvider services, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        DateTime at = asOfUtc ?? now;
        int limit = historyLimit ?? 100;
        if (universeId <= 0 || at.Kind != DateTimeKind.Utc
            || at < now.AddDays(-45) || at > now.AddMinutes(1) || limit is < 1 or > 100)
            return BackendHttpResults.Invalid("growth-card",
                "Use positive universeId, UTC asOfUtc within last 45 days, historyLimit 1..100.");
        var reader = services.GetService<IGameGrowthCardReader>();
        if (reader is null) return BackendHttpResults.Unavailable("growth_card_reader_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        GameGrowthCard? card = await reader.ReadAsync(universeId, at, limit, cancellationToken);
        return card is null
            ? Results.Problem(statusCode: 404, title: "no_retained_game_evidence",
                detail: "No compatible retained data at this as-of instant; this does not prove the Roblox game never existed.")
            : Results.Ok(card);
    }
}
