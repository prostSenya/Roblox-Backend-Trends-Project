using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class LabelTrendEndpoints
{
	public static IEndpointRouteBuilder MapLabelTrendEndpoints(this IEndpointRouteBuilder app)
	{
		var api = app.MapGroup("/api/v1/roblox/label-trends").WithTags("Roblox label trends (retained data)");
		api.MapGet("", ReadAsync).Produces<LabelTrendReport>().ProducesValidationProblem().ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> ReadAsync(string? labelType, string? metric, int? days,
		DateTime? asOfUtc, IServiceProvider provider, CancellationToken cancellationToken)
	{
		string type = labelType ?? "mechanic";
		string m = metric ?? "visits";
		int period = days ?? 7;
		DateTime asOf = asOfUtc ?? DateTime.UtcNow;
		DateTime now = DateTime.UtcNow;
		if (type is not ("mechanic" or "theme") || m is not ("ccu" or "visits")
			|| GameGrowthPolicy.PeriodsInDays.Contains(period) == false
			|| asOf.Kind != DateTimeKind.Utc || asOf < now.AddDays(-45) || asOf > now.AddMinutes(1))
		{
			return BackendHttpResults.Invalid("labelTrends", "Use labelType=mechanic|theme, metric=ccu|visits, days=1|3|7, UTC asOfUtc within 45 days.");
		}

		var reader = provider.GetService<ILabelTrendReader>();
		return reader is null ? BackendHttpResults.Unavailable("label_trends_reader_not_configured")
			: Results.Ok(await reader.ReadAsync(type, m, period, asOf, cancellationToken));
	}
}
