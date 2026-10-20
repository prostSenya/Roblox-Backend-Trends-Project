using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class RobloxDiscoveryEndpoints
{
	public static IEndpointRouteBuilder MapRobloxDiscoveryEndpoints(this IEndpointRouteBuilder app)
	{
		var api = app.MapGroup("/api/v1/roblox/discovery").WithTags("Roblox discovery");
		api.MapGet("/catalog", () => Results.Ok(RobloxGenreCatalog.Read())).WithName("GetRobloxDiscoveryGenreCatalog")
			.Produces<RobloxDiscoveryCatalogDto>();
		api.MapGet("/runs/{runId:guid}/games", GetUniqueGamesAsync).WithName("GetRobloxDiscoveryUniqueGames")
			.Produces<PagedResult<RobloxDiscoveryUniqueGameDto>>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapPost("/jobs/genres", CreateGenreAsync).WithName("CreateRobloxGenreDiscoveryJob")
			.Produces<JobAcceptedDto>(202).ProducesProblem(503);
		api.MapPost("/jobs", CreateAsync).WithName("CreateRobloxDiscoveryJob")
			.Produces<JobAcceptedDto>(202).ProducesProblem(503);
		api.MapGet("/jobs/{jobId:guid}", async (Guid jobId, IRobloxDiscoveryJobs jobs, CancellationToken token) =>
			BackendHttpResults.From(await jobs.GetStatusAsync(jobId, token))).WithName("GetRobloxDiscoveryJob")
			.Produces<RobloxDiscoveryJobStatusDto>().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/runs/{runId:guid}", async (Guid runId, IRobloxDiscoveryJobs jobs, CancellationToken token) =>
			BackendHttpResults.From(await jobs.GetRunAsync(runId, token))).WithName("GetRobloxDiscoveryRun")
			.Produces<RobloxDiscoveryRunDto>().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/runs", ListAsync).WithName("GetRobloxDiscoveryRuns")
			.Produces<PagedResult<RobloxDiscoveryRunSummaryDto>>().ProducesValidationProblem().ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> CreateAsync(IRobloxDiscoveryJobs jobs, CancellationToken cancellationToken)
	{
		BackendResult<JobAcceptedDto> result = await jobs.CreateAsync(cancellationToken);
		return result.Kind == BackendResultKind.Success
			? Results.Accepted($"/api/v1/roblox/discovery/jobs/{result.Value!.JobId:D}", result.Value)
			: BackendHttpResults.From(result);
	}

	private static async Task<IResult> CreateGenreAsync(IRobloxDiscoveryJobs jobs, CancellationToken cancellationToken)
	{
		BackendResult<JobAcceptedDto> result = await jobs.CreateGenreAsync(cancellationToken);
		return result.Kind == BackendResultKind.Success
			? Results.Accepted($"/api/v1/roblox/discovery/jobs/{result.Value!.JobId:D}", result.Value)
			: BackendHttpResults.From(result);
	}

	private static async Task<IResult> GetUniqueGamesAsync(Guid runId, int? page, int? pageSize, string? sourceSortId,
		string? genreL1, string? search, string? sortBy, bool? bothGeneral, IRobloxDiscoveryJobs jobs, CancellationToken cancellationToken)
	{
		var pagination = new PageQuery(page ?? 1, pageSize ?? 25);
		if (!pagination.IsValid || sourceSortId?.Length > 128 || genreL1?.Length > 512 || search?.Length > 256
			|| sortBy is not (null or "universe_id" or "ccu_desc" or "ccu_asc" or "top_position" or "up_position" or "collection_position" or "name"))
			return BackendHttpResults.Invalid("discovery_query", "Use valid pagination, supported sortBy and bounded source-sort, genre and search filters.");
		var result = await jobs.GetRunAsync(runId, cancellationToken);
		return result.Kind == BackendResultKind.Success
			? Results.Ok(RobloxDiscoveryGames.Read(result.Value!, pagination, sourceSortId, genreL1, search, sortBy, bothGeneral ?? false))
			: BackendHttpResults.From(result);
	}

	private static async Task<IResult> ListAsync(int? page, int? pageSize, IRobloxDiscoveryJobs jobs, CancellationToken cancellationToken)
	{
		var query = new PageQuery(page ?? 1, pageSize ?? 25);
		return query.IsValid
			? BackendHttpResults.From(await jobs.ListRunsAsync(query, cancellationToken))
			: BackendHttpResults.Invalid("pagination", "Use page >= 1 and pageSize between 1 and 100.");
	}
}
