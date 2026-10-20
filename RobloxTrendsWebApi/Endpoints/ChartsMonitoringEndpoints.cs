using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Endpoints;

public static class ChartsMonitoringEndpoints
{
    public static IEndpointRouteBuilder MapChartsMonitoringEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/monitoring/charts/status", async (
            IChartsMonitoringReader reader, IReadinessProbe readiness, CancellationToken cancellationToken) =>
        {
            string? error = await readiness.GetErrorAsync(cancellationToken);
            return error is not null
                ? BackendHttpResults.Unavailable(error)
                : Results.Ok(await reader.GetStatusAsync(cancellationToken));
        }).WithTags("Roblox Charts Monitoring").ProducesProblem(503);
        return endpoints;
    }
}
