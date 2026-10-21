using System.Security.Cryptography;
using System.Text;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Endpoints;

/// <summary>Controls only future scheduling, not already queued or running jobs.</summary>
internal static class SchedulerControlEndpoints
{
    public static IEndpointRouteBuilder MapSchedulerControlEndpoints(this IEndpointRouteBuilder app, bool remoteAccess = false)
    {
        var group = app.MapGroup("/api/v1/monitoring/scheduler/control")
            .WithTags("Scheduler control");
        group.MapGet("", async (ISchedulerControlStore store, CancellationToken cancellationToken) =>
            Results.Ok(await store.ReadAsync(cancellationToken)))
            .WithName("GetSchedulerControl").ProducesProblem(503);
        RouteHandlerBuilder update = group.MapPut("", UpdateAsync).WithName("UpdateSchedulerControl")
            .ProducesProblem(403).ProducesProblem(409).ProducesProblem(503).ProducesValidationProblem();
        if (remoteAccess)
        {
            update.RequireAuthorization(Roblox.Trends.Api.Foundation.RemoteAccessPolicies.SchedulerPolicy);
        }
        return app;
    }

    private static async Task<IResult> UpdateAsync(SchedulerControlUpdate update, HttpContext context,
        IConfiguration configuration, ISchedulerControlStore store, CancellationToken cancellationToken)
    {
        // Never expose unauthenticated mutable controls on local desktop OR hosted APIs.
        string? configured = configuration["SchedulerControl:WriteToken"];
        if (string.IsNullOrEmpty(configured) || configured.Length < 24)
            return Results.Problem(statusCode: 503, title: "scheduler_control_write_not_configured");
        string supplied = context.Request.Headers["X-Roblox-Trends-Control-Token"].ToString();
        if (supplied.Length is < 1 or > 4096 || !TokenMatches(configured, supplied))
            return Results.Problem(statusCode: 403, title: "scheduler_control_forbidden");
        if (update.ExpectedRevision < 0)
            return BackendHttpResults.Invalid("expectedRevision", "Use a non-negative revision from GET.");
        SchedulerControlState? result = await store.TryUpdateAsync(update, cancellationToken);
        return result is null
            ? Results.Conflict(new { error = "scheduler_control_revision_conflict", action = "reload_and_retry" })
            : Results.Ok(result);
    }

    private static bool TokenMatches(string expected, string supplied) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(supplied)));
}
