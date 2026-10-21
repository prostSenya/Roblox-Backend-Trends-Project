using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Application.Catalog;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class ProductRankingsEndpoints
{
	public static IEndpointRouteBuilder MapProductRankingsEndpoints(this IEndpointRouteBuilder endpoints)
	{
		endpoints.MapGet("/api/v1/snapshots/{snapshotId:guid}/rankings/games", GamesAsync)
			.WithName("GetSnapshotGameRankings").WithTags("Rankings")
			.Produces<ProductGameRankingPageDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		endpoints.MapGet("/api/v1/snapshots/{snapshotId:guid}/rankings/labels", LabelsAsync)
			.WithName("GetSnapshotLabelRankings").WithTags("Rankings")
			.Produces<ProductLabelRankingPageDto>().ProducesValidationProblem().ProducesProblem(404).ProducesProblem(503);
		return endpoints;
	}

	private static async Task<IResult> GamesAsync(Guid snapshotId, IProductRankingsReader reader, HttpContext context,
		CancellationToken cancellationToken, int page = 1, int pageSize = 25, string sortBy = "opportunity",
		string? search = null, string? mechanic = null, string? theme = null, string? phase = null)
	{
		var query = new ProductGameRankingQuery(new PageQuery(page, pageSize), sortBy, search, mechanic, theme, phase);
		if (snapshotId == Guid.Empty || query.IsValid == false)
		{
			return BackendHttpResults.Invalid("rankings", "Use a retained snapshot ID, bounded page, supported sort/phase and bounded filters.");
		}
		context.Response.Headers.CacheControl = "no-store";
		return BackendHttpResults.From(await reader.ReadGamesAsync(snapshotId, query, cancellationToken));
	}

	private static async Task<IResult> LabelsAsync(Guid snapshotId, IProductRankingsReader reader, HttpContext context,
		CancellationToken cancellationToken, int page = 1, int pageSize = 25, string labelType = "mechanic", string sortBy = "opportunity")
	{
		var query = new ProductLabelRankingQuery(new PageQuery(page, pageSize), labelType, sortBy);
		if (snapshotId == Guid.Empty || query.IsValid == false)
		{
			return BackendHttpResults.Invalid("rankings", "Use a retained snapshot ID, bounded page, mechanic/theme/social_format and supported sort.");
		}
		context.Response.Headers.CacheControl = "no-store";
		return BackendHttpResults.From(await reader.ReadLabelsAsync(snapshotId, query, cancellationToken));
	}
}
