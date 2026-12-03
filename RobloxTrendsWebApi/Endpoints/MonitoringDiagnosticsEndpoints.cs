using System.Globalization;
using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Api.Endpoints;

public static class MonitoringDiagnosticsEndpoints
{
    public static IEndpointRouteBuilder MapMonitoringDiagnosticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/monitoring/alerts", ReadAlertsAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringAlertsPage>()
            .ProducesValidationProblem().ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/alerts/{incidentId:guid}", ReadAlertAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringAlertDetail>()
            .ProducesProblem(404).ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/events", ReadEventsAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringEventPage>()
            .ProducesValidationProblem().ProducesProblem(410).ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/measurements/freshness", ReadFreshnessAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringFreshnessPage>()
            .ProducesValidationProblem().ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/runtime", ReadRuntimeAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringRuntimeReport>()
            .ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/catalog/coverage", ReadCoverageAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringCatalogCoverage>()
            .ProducesValidationProblem().ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/jobs", ReadJobsAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringJobsPage>()
            .ProducesValidationProblem().ProducesProblem(503);
        endpoints.MapGet("/api/v1/monitoring/jobs/summary", ReadJobsSummaryAsync)
            .WithTags("Monitoring diagnostics (read-only)").Produces<MonitoringJobsSummary>()
            .ProducesValidationProblem().ProducesProblem(503);
        return endpoints;
    }

    private static async Task<IResult> ReadAlertsAsync(string? status, string? severity,
        string? ruleCode, string? sourceId, int? limit, string? cursor,
        string? workerRole, Guid? workerInstanceId,
        IServiceProvider provider, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringAlertReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_alerts_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try
        {
            var query = new MonitoringAlertsQuery(status ?? "all", severity,
                ruleCode, sourceId, limit ?? 50, cursor, workerRole, workerInstanceId);
            return Results.Ok(await reader.ReadAsync(query, cancellationToken));
        }
        catch (ArgumentException)
        {
            return BackendHttpResults.Invalid("alerts", "Invalid alert filters, cursor or limit (1..100).");
        }
    }

    private static async Task<IResult> ReadAlertAsync(Guid incidentId,
        IServiceProvider provider, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringAlertReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_alerts_not_configured");
        if (incidentId == Guid.Empty)
            return BackendHttpResults.Invalid("incidentId", "Incident ID must be nonempty.");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        MonitoringAlertDetail? detail = await reader.ReadDetailAsync(incidentId, cancellationToken);
        return detail is null ? Results.NotFound() : Results.Ok(detail);
    }

    private static async Task<IResult> ReadEventsAsync(string? kind, string? sourceId,
        long? universeId, Guid? jobId, Guid? runId, int? limit, string? cursor,
        IServiceProvider provider, IReadinessProbe readiness, CancellationToken cancellationToken)
    {
        var eventReader = provider.GetService<IMonitoringEventReader>();
        if (eventReader is null) return BackendHttpResults.Unavailable("monitoring_events_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try
        {
            var query = new MonitoringEventsQuery(kind, sourceId, universeId, jobId, runId, limit ?? 50, cursor);
            return Results.Ok(await eventReader.ReadAsync(query, cancellationToken));
        }
        catch (MonitoringEventCursorExpiredException)
        {
            return Results.Problem(statusCode: 410, title: "event_cursor_expired",
                detail: "Retained event history has moved; discard cursor and resync from the first page.");
        }
        catch (ArgumentException)
        {
            return BackendHttpResults.Invalid("events", "Invalid event filters, cursor or limit (1..100).");
        }
    }

    private static async Task<IResult> ReadFreshnessAsync(string? mode, int? limit,
        long? afterUniverseId, IServiceProvider provider, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var diagnostics = provider.GetService<IMonitoringDiagnosticsReader>();
        if (diagnostics is null) return BackendHttpResults.Unavailable("monitoring_diagnostics_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try
        {
            return Results.Ok(await diagnostics.ReadObservationFreshnessAsync(
                new MonitoringFreshnessQuery(mode, limit ?? 50, afterUniverseId), cancellationToken));
        }
        catch (ArgumentException)
        {
            return BackendHttpResults.Invalid("freshness", "Invalid mode, limit (1..100), or afterUniverseId.");
        }
    }

    private static async Task<IResult> ReadRuntimeAsync(IServiceProvider provider,
        IReadinessProbe readiness, CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringDiagnosticsReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_diagnostics_not_configured");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        return Results.Ok(await reader.ReadRuntimeAsync(cancellationToken));
    }

    private static async Task<IResult> ReadCoverageAsync(string? source,
        IServiceProvider provider, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringDiagnosticsReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_diagnostics_not_configured");
        string selected = source ?? "all";
        if (selected is not ("all" or "roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer" or "roblox_universe_scan"))
            return BackendHttpResults.Invalid("source", "Choose a supported Discovery source or all.");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        return Results.Ok(await reader.ReadCoverageAsync(selected, cancellationToken));
    }

    private static async Task<IResult> ReadJobsAsync(string? sourceId, string? jobType, string? phase,
        string? fromUtc, string? toUtc, int? limit, string? cursor,
        IServiceProvider provider, IReadinessProbe readiness,
        CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringDiagnosticsReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_diagnostics_not_configured");
        if (!TryQuery(sourceId, jobType, phase, fromUtc, toUtc, limit, cursor, out var query))
            return BackendHttpResults.Invalid("jobs", "Invalid UTC window (<=45d), phase, limit (1..200), or cursor.");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try { return Results.Ok(await reader.ReadJobsAsync(query!, cancellationToken)); }
        catch (ArgumentException) { return BackendHttpResults.Invalid("cursor", "Invalid cursor or job filter."); }
    }

    private static async Task<IResult> ReadJobsSummaryAsync(string? sourceId, string? jobType, string? phase,
        string? fromUtc, string? toUtc, IServiceProvider provider,
        IReadinessProbe readiness, CancellationToken cancellationToken)
    {
        var reader = provider.GetService<IMonitoringDiagnosticsReader>();
        if (reader is null) return BackendHttpResults.Unavailable("monitoring_diagnostics_not_configured");
        if (!TryQuery(sourceId, jobType, phase, fromUtc, toUtc, null, null, out var query))
            return BackendHttpResults.Invalid("jobs", "Invalid UTC window (<=45d) or job filter.");
        if (await readiness.GetErrorAsync(cancellationToken) is { } error)
            return BackendHttpResults.Unavailable(error);
        try { return Results.Ok(await reader.ReadJobsSummaryAsync(query!, cancellationToken)); }
        catch (ArgumentException) { return BackendHttpResults.Invalid("jobs", "Invalid bounded job filter."); }
    }

    private static bool TryQuery(string? sourceId, string? jobType, string? phase,
        string? fromUtc, string? toUtc, int? limit, string? cursor, out MonitoringJobsQuery? query)
    {
        query = null;
        DateTime now = DateTime.UtcNow;
        if (phase is not (null or "queued" or "running" or "retry_wait" or "deferred" or "completed" or "failed" or "unknown")
            || (limit ?? 50) is < 1 or > 200
            || !SafeToken(sourceId) || !SafeToken(jobType) || cursor?.Length > 512
            || !TryUtc(toUtc, out DateTime until, now)
            || !TryUtc(fromUtc, out DateTime from, until.AddDays(-1))
            || from >= until || until > now || from < now.AddDays(-45))
            return false;
        query = new(sourceId, jobType, phase, from, until, limit ?? 50, cursor);
        return true;
    }

    private static bool SafeToken(string? value) => value is null ||
        (value.Length is > 0 and <= 128 && value.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.'));

    private static bool TryUtc(string? raw, out DateTime value, DateTime defaultValue)
    {
        value = defaultValue;
        if (raw is null) return true;
        if (raw.Length is < 2 or > 48 || !(raw.EndsWith('Z') ||
            (raw.Length >= 6 && (raw[^6] is '+' or '-') && raw[^3] == ':')))
            return false;
        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed)) return false;
        value = parsed.UtcDateTime;
        return true;
    }
}
