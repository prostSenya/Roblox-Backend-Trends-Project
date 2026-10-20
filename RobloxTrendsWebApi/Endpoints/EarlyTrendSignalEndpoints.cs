using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class EarlyTrendSignalEndpoints
{
    public static IEndpointRouteBuilder MapEarlyTrendSignalEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/roblox/early-signals")
            .WithTags("Roblox early signals (experimental, retained data)");
        group.MapGet("", ReadAsync).Produces<EarlySignalReport>()
            .ProducesValidationProblem().ProducesProblem(503);
        return app;
    }

    private static async Task<IResult> ReadAsync(string? labelType, string? metric, int? days,
        DateTime? asOfUtc, IServiceProvider provider, CancellationToken cancellationToken)
    {
        string type = labelType ?? "mechanic";
        string selectedMetric = metric ?? "visits";
        int windowDays = days ?? 3;
        DateTime now = DateTime.UtcNow;
        DateTime anchor = asOfUtc ?? now;
        if (type is not ("mechanic" or "theme") || selectedMetric is not ("visits" or "ccu")
            || !GameGrowthPolicy.PeriodsInDays.Contains(windowDays)
            || anchor.Kind != DateTimeKind.Utc || anchor < now.AddDays(-25) || anchor > now.AddMinutes(1))
        {
            return BackendHttpResults.Invalid("earlySignals",
                "Use labelType=mechanic|theme, metric=visits|ccu, days=1|3|7, UTC asOfUtc within 25 days.");
        }

        var reader = provider.GetService<IEarlyTrendSignalReader>();
        return reader is null ? BackendHttpResults.Unavailable("early_signals_reader_not_configured")
            : Results.Ok(await reader.ReadAsync(type, selectedMetric, windowDays, anchor, cancellationToken));
    }
}
