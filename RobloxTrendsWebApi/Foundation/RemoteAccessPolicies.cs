using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Roblox.Trends.Api.Foundation;

internal static class RemoteAccessPolicies
{
	public const string Scheme = "ResearcherToken";
	public const string Read = "research.read";
	public const string Write = "research.write";
	public const string SchedulerControl = "scheduler.control";
	public const string PermissionClaim = "research_permission";
	public const string ExpiryClaim = "credential_expires_at_utc";
	public const string ResearchPolicy = "ResearchApi";
	public const string SchedulerPolicy = "SchedulerAdmin";

	public static IServiceCollection AddRemoteAccess(this IServiceCollection services, RemoteAccessProfile profile)
	{
		services.AddSingleton(profile);
		if (profile.AuthEnabled == false)
		{
			return services;
		}
		services.AddAuthentication(Scheme).AddScheme<AuthenticationSchemeOptions, ResearcherTokenHandler>(Scheme, _ => { });
		services.AddAuthorization(options =>
		{
			var research = new AuthorizationPolicyBuilder(Scheme).RequireAuthenticatedUser()
				.RequireAssertion(context => context.Resource is HttpContext http
					&& context.User.HasClaim(PermissionClaim, HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) ? Read : Write))
				.Build();
			options.AddPolicy(ResearchPolicy, research);
			options.DefaultPolicy = research;
			options.FallbackPolicy = research;
			options.AddPolicy(SchedulerPolicy, policy => policy.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser()
				.RequireClaim(PermissionClaim, SchedulerControl));
		});
		return services;
	}
}
