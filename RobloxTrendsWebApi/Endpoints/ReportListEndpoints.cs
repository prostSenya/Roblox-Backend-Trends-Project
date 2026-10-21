using Roblox.Trends.Application.Analysis;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class ReportListEndpoints
{
	public static IEndpointRouteBuilder MapReportListEndpoints(this IEndpointRouteBuilder endpoints)
	{
		endpoints.MapGet("/api/v1/reports", GetReportsAsync)
			.WithName("GetReports").WithTags("Reports")
			.Produces<ReportPageDto>().ProducesValidationProblem().ProducesProblem(503);
		return endpoints;
	}

	private static async Task<IResult> GetReportsAsync(IReportReader reader, TimeProvider clock, HttpContext context,
		CancellationToken cancellationToken, int pageSize = 25, string? cursor = null)
	{
		if (ReportListQuery.TryCreate(pageSize, cursor, clock.GetUtcNow().UtcDateTime, out var query, out string? error) == false)
		{
			return BackendHttpResults.Invalid("pagination", error!);
		}
		context.Response.Headers.CacheControl = "no-store";
		return BackendHttpResults.From(await reader.ReadAsync(query!, cancellationToken));
	}
}
