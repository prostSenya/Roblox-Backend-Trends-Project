using Roblox.Trends.Application.Growth;
using Roblox.Trends.Application.Mechanics;

namespace Roblox.Trends.Api.Endpoints;

internal static class MechanicThemeCombinationEndpoints
{
	public static IEndpointRouteBuilder MapMechanicThemeCombinationEndpoints(this IEndpointRouteBuilder app)
	{
		app.MapGet("/api/v1/roblox/mechanic-theme-combinations", ReadAsync)
			.WithTags("Roblox mechanic + theme combinations (research-only)")
			.Produces<MechanicThemeCombinationReport>()
			.ProducesValidationProblem().ProducesProblem(503);
		return app;
	}

	private static async Task<IResult> ReadAsync(string? metric, int? days, int? limit,
		DateTime? asOfUtc, IServiceProvider provider, CancellationToken cancellationToken)
	{
		string selectedMetric = metric ?? "visits";
		int selectedDays = days ?? 3;
		int selectedLimit = limit ?? MechanicThemeCombinationPolicy.DefaultResults;
		DateTime at = asOfUtc ?? DateTime.UtcNow;
		DateTime now = DateTime.UtcNow;
		if (selectedMetric is not ("visits" or "ccu")
			|| GameGrowthPolicy.PeriodsInDays.Contains(selectedDays) == false
			|| selectedLimit is < 1 or > MechanicThemeCombinationPolicy.MaximumResults
			|| at.Kind != DateTimeKind.Utc || at < now.AddDays(-45) || at > now.AddMinutes(1))
		{
			return BackendHttpResults.Invalid("mechanicThemeCombinations",
				"Use metric=visits|ccu, days=1|3|7, limit=1..100 and UTC asOfUtc within 45 days.");
		}

		var reader = provider.GetService<IMechanicThemeCombinationReader>();
		return reader is null ? BackendHttpResults.Unavailable("mechanic_theme_combination_reader_not_configured")
			: Results.Ok(await reader.ReadAsync(selectedMetric, selectedDays, at, selectedLimit, cancellationToken));
	}
}
