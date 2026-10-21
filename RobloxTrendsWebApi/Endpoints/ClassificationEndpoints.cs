using System.Security.Claims;
using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Application.Classification;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class ClassificationEndpoints
{
	public static IEndpointRouteBuilder MapClassificationEndpoints(this IEndpointRouteBuilder app)
	{
		var api = app.MapGroup("/api/v1").WithTags("Classifications");
		api.MapGet("/content", ReadContentAsync).WithName("GetExternalContent")
			.Produces<PagedResult<ExternalContentDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapGet("/classifications/suggestions", ListAsync).WithName("GetClassificationSuggestions")
			.Produces<PagedResult<ClassificationSuggestionDto>>().ProducesValidationProblem().ProducesProblem(503);
		api.MapPost("/classifications/suggestions", GenerateAsync).WithName("GenerateClassificationSuggestions")
			.Produces<ClassificationBatchDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapPost("/classifications/proposals", ProposeAsync).WithName("ProposeClassification")
			.Produces<ClassificationSuggestionDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		api.MapPost("/classifications/{id:guid}/review", ReviewAsync).WithName("ReviewClassification")
			.Produces<ClassificationSuggestionDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(409).ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> GenerateAsync(ClassificationGenerateRequestDto request,
		IContentClassification classifications, CancellationToken cancellationToken)
	{
		return ClassificationRequestValidator.IsValid(request)
			? BackendHttpResults.From(await classifications.GenerateAsync(request, cancellationToken))
			: BackendHttpResults.Invalid("classification", "Select 1..100 positive Universe IDs, up to 100 content IDs and up to 20 mechanic/theme phrase rules.");
	}

	private static async Task<IResult> ProposeAsync(ClassificationProposalRequestDto request,
		IContentClassification classifications, CancellationToken cancellationToken)
	{
		return ClassificationRequestValidator.IsValid(request)
			? BackendHttpResults.From(await classifications.ProposeAsync(request, cancellationToken))
			: BackendHttpResults.Invalid("classification", "Provide a canonical game/content target, a supported label, a reason and the evidence scope required by the label type.");
	}

	private static async Task<IResult> ReviewAsync(Guid id, ClassificationReviewRequestDto request,
		HttpContext context, IContentClassification classifications, CancellationToken cancellationToken)
	{
		if (context.User.Identity?.AuthenticationType == RemoteAccessPolicies.Scheme)
		{
			// Remote review provenance belongs to the authenticated actor, never an editable body field.
			request = request with { Reviewer = context.User.FindFirstValue(ClaimTypes.NameIdentifier)! };
		}
		return id != Guid.Empty && ClassificationRequestValidator.IsValid(request)
			? BackendHttpResults.From(await classifications.ReviewAsync(id, request, cancellationToken))
			: BackendHttpResults.Invalid("classification", "Provide an ID, accept/reject decision, expected status and reviewer name.");
	}

	private static async Task<IResult> ListAsync(IContentClassification classifications, CancellationToken cancellationToken,
		int page = 1, int pageSize = 25, string? status = null, string? targetKind = null, string? targetId = null)
	{
		var query = new ClassificationSuggestionQuery(new PageQuery(page, pageSize), status, targetKind, targetId);
		return ClassificationRequestValidator.IsValid(query)
			? BackendHttpResults.From(await classifications.ListAsync(query, cancellationToken))
			: BackendHttpResults.Invalid("classification", "Provide valid pagination, a supported status and a canonical target filter.");
	}

	private static async Task<IResult> ReadContentAsync(IContentClassification classifications, CancellationToken cancellationToken,
		int page = 1, int pageSize = 25, string? sourceId = null)
	{
		var pagination = new PageQuery(page, pageSize);
		return pagination.IsValid && ClassificationRequestValidator.IsSource(sourceId)
			? BackendHttpResults.From(await classifications.ReadContentAsync(pagination, sourceId, cancellationToken))
			: BackendHttpResults.Invalid("content", "Provide valid pagination and a supported external source.");
	}
}
