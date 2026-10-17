using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Exports;
using Roblox.Trends.Application.Jobs;
using Roblox.Trends.Application.Persistence;
using Roblox.Trends.Infrastructure.Sources;
using Roblox.Trends.Contracts;
using Roblox.Trends.Domain;

namespace Roblox.Trends.Api.Endpoints;

internal static class TrendEndpoints
{
	private const int MaximumFilterLength = 200;

	public static IEndpointRouteBuilder MapTrendEndpoints(this IEndpointRouteBuilder app)
	{
		var api = app.MapGroup("/api/v1");
		api.MapGet("/sources", (IConfiguration configuration) => Results.Ok(SourceRegistration.GetCapabilities(configuration)))
			.WithName("GetSourceCapabilities").WithTags("Sources");
		api.MapPost("/sources/{sourceId}/collections", CreateExternalCollectionAsync).WithName("CreateExternalCollection").WithTags("Sources")
			.Produces<JobAcceptedDto>(202).ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/sources/collection/jobs/{jobId:guid}", GetExternalCollectionStatusAsync).WithName("GetExternalCollectionJob").WithTags("Sources")
			.Produces<CollectionJobStatusDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/sources/{sourceId}/observations", GetExternalObservationsAsync).WithName("GetExternalObservations").WithTags("Sources")
			.Produces<PagedResult<ExternalObservationListItemDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapPost("/games/{universeId:long}/collections", CreateCollectionAsync).WithName("CreateRobloxCollection").WithTags("Sources")
			.Produces<JobAcceptedDto>(202).ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/collection/jobs/{jobId:guid}", GetCollectionStatusAsync).WithName("GetCollectionJob").WithTags("Sources")
			.Produces<CollectionJobStatusDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/games", GetGamesAsync).WithName("GetGames").WithTags("Games")
			.Produces<PagedResult<GameListItemDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/games/{universeId:long}", GetGameAsync).WithName("GetGame").WithTags("Games")
			.Produces<GameDetailsDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/mechanics", GetMechanicsAsync).WithName("GetMechanics").WithTags("Rankings")
			.Produces<PagedResult<MechanicRowDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/themes", GetThemesAsync).WithName("GetThemes").WithTags("Rankings")
			.Produces<PagedResult<ThemeRowDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapPost("/analysis/jobs", CreateAnalysisAsync).WithName("CreateAnalysisJob").WithTags("Analysis")
			.Produces<JobAcceptedDto>(202).ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/analysis/jobs/{jobId:guid}", GetAnalysisStatusAsync).WithName("GetAnalysisJob").WithTags("Analysis")
			.Produces<AnalysisJobStatusDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapGet("/snapshots/{snapshotId:guid}", GetSnapshotAsync).WithName("GetSnapshot").WithTags("Analysis")
			.Produces<AnalysisSnapshotDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapPost("/reports/{reportId:guid}/exports/google-drive", CreateExportAsync).WithName("CreateGoogleDriveExport").WithTags("Exports")
			.Produces<ExportJobAcceptedDto>(202).ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/exports/{jobId:guid}", GetExportStatusAsync).WithName("GetExportJob").WithTags("Exports")
			.Produces<ExportJobStatusDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> GetGamesAsync(
		ITrendCatalog catalog, CancellationToken cancellationToken,
		int page = 1, int pageSize = 25, string? search = null, string? mechanic = null, string? theme = null)
	{
		var pagination = new PageQuery(page, pageSize);
		if (pagination.IsValid == false)
		{
			return InvalidPagination();
		}

		if (search?.Length > MaximumFilterLength || mechanic?.Length > MaximumFilterLength || theme?.Length > MaximumFilterLength)
		{
			return BackendHttpResults.Invalid("filters", "Search, mechanic and theme must not exceed 200 characters.");
		}

		return BackendHttpResults.From(await catalog.GetGamesAsync(new GameQuery(pagination, search, mechanic, theme), cancellationToken));
	}

	private static async Task<IResult> GetGameAsync(long universeId, ITrendCatalog catalog, CancellationToken cancellationToken)
	{
		if (universeId <= 0)
		{
			return BackendHttpResults.Invalid("universeId", "Universe ID must be positive.");
		}

		return BackendHttpResults.From(await catalog.GetGameAsync(new UniverseId(universeId), cancellationToken));
	}

	private static async Task<IResult> GetMechanicsAsync(
		ITrendCatalog catalog, CancellationToken cancellationToken, int page = 1, int pageSize = 25)
	{
		var pagination = new PageQuery(page, pageSize);
		return pagination.IsValid
			? BackendHttpResults.From(await catalog.GetMechanicsAsync(pagination, cancellationToken))
			: InvalidPagination();
	}

	private static async Task<IResult> GetThemesAsync(
		ITrendCatalog catalog, CancellationToken cancellationToken, int page = 1, int pageSize = 25)
	{
		var pagination = new PageQuery(page, pageSize);
		return pagination.IsValid
			? BackendHttpResults.From(await catalog.GetThemesAsync(pagination, cancellationToken))
			: InvalidPagination();
	}

	private static async Task<IResult> CreateAnalysisAsync(AnalysisJobRequestDto request, IAnalysisJobs jobs, CancellationToken cancellationToken)
	{
		var errors = AnalysisRequestValidator.Validate(request);
		if (errors.Count > 0)
		{
			return Results.ValidationProblem(errors.ToDictionary(pair => pair.Key, pair => pair.Value));
		}

		var result = await jobs.CreateAsync(request, cancellationToken);
		return BackendHttpResults.From(result, result.Value is null ? null : $"/api/v1/analysis/jobs/{result.Value.JobId}");
	}

	private static async Task<IResult> GetAnalysisStatusAsync(Guid jobId, IAnalysisJobs jobs, CancellationToken cancellationToken) =>
		jobId == Guid.Empty ? BackendHttpResults.Invalid("jobId", "Job ID must not be empty.")
			: BackendHttpResults.From(await jobs.GetStatusAsync(jobId, cancellationToken));

	private static async Task<IResult> GetSnapshotAsync(Guid snapshotId, IAnalysisJobs jobs, CancellationToken cancellationToken) =>
		snapshotId == Guid.Empty ? BackendHttpResults.Invalid("snapshotId", "Snapshot ID must not be empty.")
			: BackendHttpResults.From(await jobs.GetSnapshotAsync(snapshotId, cancellationToken));

	private static async Task<IResult> CreateExportAsync(Guid reportId, IExportJobs jobs, CancellationToken cancellationToken, string format = "json")
	{
		if (reportId == Guid.Empty)
		{
			return BackendHttpResults.Invalid("reportId", "Report ID must not be empty.");
		}
		if (format is not ("json" or "csv"))
		{
			return BackendHttpResults.Invalid("format", "Export format must be json or csv.");
		}

		var result = await jobs.CreateGoogleDriveAsync(reportId, format, cancellationToken);
		return BackendHttpResults.From(result, result.Value is null ? null : $"/api/v1/exports/{result.Value.JobId}");
	}

	private static async Task<IResult> GetExportStatusAsync(Guid jobId, IExportJobs jobs, CancellationToken cancellationToken) =>
		jobId == Guid.Empty ? BackendHttpResults.Invalid("jobId", "Job ID must not be empty.")
			: BackendHttpResults.From(await jobs.GetStatusAsync(jobId, cancellationToken));

	private static IResult InvalidPagination() => BackendHttpResults.Invalid(
		"pagination", $"Page must be 1..{PageQuery.MaximumPage}; pageSize must be 1..{PageQuery.MaximumPageSize}.");

	private static async Task<IResult> CreateCollectionAsync(long universeId, ICollectionJobs jobs, CancellationToken cancellationToken)
	{
		if (universeId <= 0)
		{
			return BackendHttpResults.Invalid("universeId", "Universe ID must be positive.");
		}

		var result = await jobs.CreateRobloxAsync(universeId, cancellationToken);
		return BackendHttpResults.From(result, result.Value is null ? null : $"/api/v1/collection/jobs/{result.Value.JobId}");
	}

	private static async Task<IResult> GetCollectionStatusAsync(Guid jobId, ICollectionJobs jobs, CancellationToken cancellationToken) =>
		jobId == Guid.Empty ? BackendHttpResults.Invalid("jobId", "Job ID must not be empty.")
			: BackendHttpResults.From(await jobs.GetStatusAsync(jobId, cancellationToken));

	private static async Task<IResult> CreateExternalCollectionAsync(
		string sourceId, ExternalCollectionRequestDto request, IExternalCollectionJobs jobs, IConfiguration configuration, CancellationToken cancellationToken)
	{
		if (sourceId == "youtube" && string.IsNullOrWhiteSpace(configuration["Sources:YouTube:ApiKey"]))
		{
			return BackendHttpResults.Unavailable("youtube_credentials_not_configured");
		}
		var result = await jobs.CreateAsync(sourceId, request, cancellationToken);
		return BackendHttpResults.From(result, result.Value is null ? null : $"/api/v1/sources/collection/jobs/{result.Value.JobId}");
	}

	private static async Task<IResult> GetExternalCollectionStatusAsync(Guid jobId, IExternalCollectionJobs jobs, CancellationToken cancellationToken) =>
		jobId == Guid.Empty ? BackendHttpResults.Invalid("jobId", "Job ID must not be empty.")
			: BackendHttpResults.From(await jobs.GetStatusAsync(jobId, cancellationToken));

	private static async Task<IResult> GetExternalObservationsAsync(
		string sourceId, IExternalObservationReader reader, CancellationToken cancellationToken,
		int page = 1, int pageSize = 25, string? externalEntityId = null)
	{
		var pagination = new PageQuery(page, pageSize);
		if (pagination.IsValid == false)
		{
			return InvalidPagination();
		}
		if (sourceId is not ("youtube" or "tiktok" or "google_trends" or "wordstat") || externalEntityId?.Length > 256)
		{
			return BackendHttpResults.Invalid("source", "Provide a supported external source and an entity ID of at most 256 characters.");
		}
		return BackendHttpResults.From(await reader.ReadAsync(sourceId, pagination, externalEntityId, cancellationToken));
	}
}
