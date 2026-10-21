using System.Globalization;
using System.Security.Claims;
using Roblox.Trends.Api.Foundation;
using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Endpoints;

internal static class BackendCapabilitiesEndpoints
{
	public static IEndpointRouteBuilder MapBackendCapabilitiesEndpoints(this IEndpointRouteBuilder endpoints, bool localDesktop, bool persistenceConfigured)
	{
		endpoints.MapGet("/api/v1/capabilities", (HttpContext context) =>
		{
			List<string> capabilities = ["capabilities", "sources.catalog"];
			if (persistenceConfigured)
			{
				capabilities.AddRange(["games.detail", "reports.list", "reports.download", "product.rankings.v7", "classification.review",
					"search.import.google-trends", "exports.jobs", "discovery.catalog", "monitoring.diagnostics", "dashboard.kpi_history",
					"research.reports", "analysis.jobs", "collection.jobs", "discovery.jobs"]);
				if (localDesktop || context.User.HasClaim(RemoteAccessPolicies.PermissionClaim, RemoteAccessPolicies.SchedulerControl))
				{
					capabilities.Add("scheduler.control");
				}
			}
			return Results.Ok(new BackendCapabilitiesDto("1", RemoteRequestGuards.ContractsVersion, RemoteRequestGuards.MinimumConsumerVersion,
				RemoteRequestGuards.SupportedContractsMajor, localDesktop ? "local_desktop" : "configured_database", localDesktop == false,
				ReadResearcher(context.User), capabilities));
		}).WithTags("Compatibility").WithName("GetBackendCapabilities");
		endpoints.MapGet("/api/v1/me", (HttpContext context) => ReadResearcher(context.User) is { } researcher
			? Results.Ok(researcher) : Results.Problem(statusCode: 409, title: "local_profile_has_no_researcher"))
			.WithTags("Compatibility").WithName("GetCurrentResearcher");
		return endpoints;
	}

	private static ApiResearcherDto? ReadResearcher(ClaimsPrincipal principal)
	{
		if (principal.Identity?.IsAuthenticated != true)
		{
			return null;
		}
		return new(principal.FindFirstValue(ClaimTypes.NameIdentifier)!, principal.FindFirstValue(ClaimTypes.Name)!,
			principal.FindAll(RemoteAccessPolicies.PermissionClaim).Select(claim => claim.Value).Order(StringComparer.Ordinal).ToArray(),
			DateTime.Parse(principal.FindFirstValue(RemoteAccessPolicies.ExpiryClaim)!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
	}
}
