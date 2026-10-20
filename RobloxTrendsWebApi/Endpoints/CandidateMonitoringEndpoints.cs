using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Endpoints;

public static class CandidateMonitoringEndpoints
{
    public static IEndpointRouteBuilder MapCandidateMonitoringEndpoints(this IEndpointRouteBuilder endpoints, bool enabled)
    {
        endpoints.MapGet("/api/v1/monitoring/candidates/status", async (
            ICandidateMonitoringReader reader, IReadinessProbe readiness, CancellationToken cancellationToken) =>
        {
            string? error = await readiness.GetErrorAsync(cancellationToken);
            return error is not null
                ? BackendHttpResults.Unavailable(error)
                : Results.Ok(await reader.GetStatusAsync(enabled, cancellationToken));
        }).WithTags("Roblox Candidate Monitoring").ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/candidates/games/{universeId:long}", async (
            long universeId, ICandidateMonitoringReader reader, IReadinessProbe readiness,
            CancellationToken cancellationToken) =>
        {
            if (universeId <= 0) return Results.BadRequest(new { code = "invalid_universe_id" });
            string? error = await readiness.GetErrorAsync(cancellationToken);
            return error is not null
                ? BackendHttpResults.Unavailable(error)
                : Results.Ok(await reader.GetGameStatusAsync(universeId, enabled, cancellationToken));
        }).WithTags("Roblox Candidate Monitoring").ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/candidates/qualification", async (
            ICandidateMonitoringReader reader, IReadinessProbe readiness, CancellationToken cancellationToken) =>
        {
            string? error = await readiness.GetErrorAsync(cancellationToken);
            return error is not null ? BackendHttpResults.Unavailable(error)
                : Results.Ok(await reader.GetRetainedQualificationAsync(cancellationToken));
        }).WithTags("Roblox Candidate Monitoring").ProducesProblem(503);
        return endpoints;
    }
}
