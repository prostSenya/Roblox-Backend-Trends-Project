using Roblox.Trends.Application.Dashboard;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class DashboardHistoryEndpoints
{
	public static IEndpointRouteBuilder MapDashboardHistoryEndpoints(this IEndpointRouteBuilder endpoints)
	{
		endpoints.MapGet("/api/v1/dashboard/history", ReadAsync).WithName("GetDashboardKpiHistory")
			.WithTags("Dashboard").Produces<DashboardHistoryDto>().ProducesValidationProblem().ProducesProblem(503);
		return endpoints;
	}

	private static async Task<IResult> ReadAsync(HttpContext context, IServiceProvider services,
		CancellationToken cancellationToken, int historyDays = 7)
	{
		if (DashboardHistoryPolicy.IsValidHistoryDays(historyDays) == false)
		{
			return BackendHttpResults.Invalid("historyDays", "Use 7, 14 or 30 UTC history days.");
		}
		context.Response.Headers.CacheControl = "no-store";
		var history = services.GetService<IDashboardHistory>();
		return history is null ? BackendHttpResults.Unavailable("dashboard_history_not_configured")
			: BackendHttpResults.From(await history.ReadAsync(historyDays, cancellationToken));
	}
}
