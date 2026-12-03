using Roblox.Trends.Application.Discovery;

namespace Roblox.Trends.Api.Endpoints;

/// <summary>Read-only, bounded retained-catalog APIs. No crawling or collection is triggered.</summary>
internal static class RobloxDiscoveryCatalogEndpoints
{
    public static IEndpointRouteBuilder MapRobloxDiscoveryCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/roblox/discovery").WithTags("Roblox discovery catalog");
        api.MapGet("/candidates/search", SearchAsync).WithName("SearchRetainedDiscoveryCandidates")
            .ProducesProblem(503).ProducesValidationProblem();
        api.MapGet("/candidates", CandidatesAsync).WithName("GetRetainedDiscoveryCandidates")
            .ProducesProblem(503).ProducesValidationProblem();
        api.MapGet("/candidates/{universeId:long}/origins", OriginsAsync)
            .WithName("GetRetainedDiscoveryOrigins").ProducesProblem(503).ProducesValidationProblem();
        api.MapGet("/candidates/counts", CountsAsync).WithName("GetRetainedDiscoveryCounts")
            .ProducesProblem(503).ProducesValidationProblem();
        api.MapGet("/plans/{planKey}/status", StatusAsync).WithName("GetDiscoveryWorkPlanStatus")
            .ProducesProblem(503).ProducesProblem(404).ProducesValidationProblem();
        return app;
    }

    private static async Task<IResult> SearchAsync(string? source, decimal? minCcu,
        string? qualification, string? sortBy, int? page, int? pageSize, string? search,
        string? genre, string? mode, IServiceProvider provider, CancellationToken cancellationToken)
    {
        var filter = new DiscoveryBrowseFilter(source ?? "all", minCcu, qualification ?? "all",
            sortBy ?? "last_seen", page ?? 1, pageSize ?? 25, search, genre, mode);
        if (filter.Source is not ("all" or "roblox_charts" or "roblox_search" or "roblox_recommendations" or "roblox_developer" or "roblox_universe_scan")
            || filter.Qualification is not ("all" or "rising" or "not_rising" or "undetermined")
            || filter.SortBy is not ("last_seen" or "first_seen" or "universe_id" or "latest_ccu" or "ccu_growth" or "visits_rate")
            || filter.Page is < 1 or > 10000 || filter.PageSize is < 1 or > 100
            || filter.MinCcu is < 0 or > 100000000m || filter.Search?.Length > 80
            || filter.Genre?.Length > 80 || filter.Mode is not (null or "all" or "active" or "reserve" or "probe" or "charts" or "unknown"))
            return BackendHttpResults.Invalid("filters", "Invalid browse filter, sorting or page.");
        var reader = provider.GetService<IDiscoveryCatalogBrowser>();
        return reader is null ? BackendHttpResults.Unavailable("discovery_catalog_browser_not_configured")
            : Results.Ok(await reader.BrowseAsync(filter, cancellationToken));
    }

    private static async Task<IResult> CandidatesAsync(int? limit, long? afterUniverseId,
        IServiceProvider provider, CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100 || afterUniverseId is <= 0)
            return BackendHttpResults.Invalid("pagination", "Use limit 1..100 and positive afterUniverseId.");
        var catalog = provider.GetService<IDiscoveryCatalog>();
        if (catalog is null) return BackendHttpResults.Unavailable("discovery_catalog_not_configured");
        int pageSize = limit ?? 25;
        var candidates = await catalog.ListCandidatesAsync(pageSize, afterUniverseId, cancellationToken);
        return Results.Ok(new
        {
            Items = candidates,
            NextAfterUniverseId = candidates.Count == pageSize ? candidates[^1].UniverseId : (long?)null,
            Ordering = "universe_id_ascending",
            Consistency = "live_retained_evidence_snapshot_per_request",
            Retention = "45_days_maximum"
        });
    }

    private static async Task<IResult> OriginsAsync(long universeId, int? limit,
        IServiceProvider provider, CancellationToken cancellationToken)
    {
        if (universeId <= 0 || limit is < 1 or > 100)
            return BackendHttpResults.Invalid("origin", "Use a positive Universe ID and limit 1..100.");
        var catalog = provider.GetService<IDiscoveryCatalog>();
        if (catalog is null) return BackendHttpResults.Unavailable("discovery_catalog_not_configured");
        var origins = await catalog.GetOriginsAsync(universeId, limit ?? 25, cancellationToken);
        return Results.Ok(new { UniverseId = universeId, Items = origins,
            MoreMayExist = origins.Count == (limit ?? 25),
            Note = "Origins are retained evidence, not a complete lifetime history." });
    }

    private static async Task<IResult> CountsAsync(DateTime? fromUtc, DateTime? untilUtc,
        IServiceProvider provider, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        DateTime from = fromUtc ?? now.AddDays(-7);
        DateTime until = untilUtc ?? now;
        if (from.Kind != DateTimeKind.Utc || until.Kind != DateTimeKind.Utc
            || from >= until || until > now.AddMinutes(1)
            || from < now.AddDays(-45))
            return BackendHttpResults.Invalid("window", "Use a UTC window within the last 45 days.");
        var catalog = provider.GetService<IDiscoveryCatalog>();
        if (catalog is null) return BackendHttpResults.Unavailable("discovery_catalog_not_configured");
        DiscoveryCatalogCounts counts = await catalog.CountAsync(from, until, cancellationToken);
        return Results.Ok(new
        {
            AsOfUtc = now,
            RetainedUniqueUniverseIds = counts.RetainedCandidates,
            NewlyFirstSeenWithinRetainedEvidence = counts.NewlySeenWithinRetainedEvidence,
            FromUtc = counts.FromUtc,
            UntilUtc = counts.UntilUtc,
            AnalyticsQualifiedUniverseIds = (long?)null,
            AnalyticsQualifiedReason = "see_/api/v1/monitoring/candidates/qualification_for_fresh_lower_bound",
            NewnessBasis = "earliest_unexpired_discovery_origin_not_lifetime_first_seen",
            Coverage = "retained_observed_sources_only"
        });
    }

    private static async Task<IResult> StatusAsync(string planKey, IServiceProvider provider,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(planKey) || planKey.Length > 128)
            return BackendHttpResults.Invalid("planKey", "Use a bounded discovery plan key.");
        var queue = provider.GetService<IDiscoveryWorkQueue>();
        if (queue is null) return BackendHttpResults.Unavailable("discovery_frontier_not_configured");
        DiscoveryPlanStatus? status = await queue.ReadPlanStatusAsync(planKey, cancellationToken);
        return status is null ? Results.NotFound() : Results.Ok(new
        {
            Plan = status,
            TransportStatus = "not_active_by_default",
            Coverage = "finite_retained_plan_only"
        });
    }
}
