using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Roblox.Trends.Api.Foundation;

internal sealed class ResearcherTokenHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
	ILoggerFactory logger, UrlEncoder encoder, RemoteAccessProfile profile, TimeProvider timeProvider)
	: AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
	protected override Task<AuthenticateResult> HandleAuthenticateAsync()
	{
		if (Request.IsHttps == false)
		{
			return Task.FromResult(AuthenticateResult.Fail("secure_transport_required"));
		}
		if (Request.Headers.TryGetValue("Authorization", out var values) == false)
		{
			return Task.FromResult(AuthenticateResult.NoResult());
		}
		if (values.Count != 1 || values[0] is not { } authorization || authorization.Length != 50
			|| authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == false)
		{
			return Task.FromResult(AuthenticateResult.Fail("credential_invalid"));
		}
		string token = authorization[7..];
		if (token.Any(character => char.IsAsciiLetterOrDigit(character) == false && character is not ('-' or '_'))
			|| FindCredential(token, timeProvider.GetUtcNow().UtcDateTime) is not { } credential)
		{
			return Task.FromResult(AuthenticateResult.Fail("credential_invalid"));
		}
		var claims = new List<Claim>
		{
			new(ClaimTypes.NameIdentifier, credential.Subject), new(ClaimTypes.Name, credential.DisplayName),
			new(RemoteAccessPolicies.ExpiryClaim, credential.ExpiresAtUtc.ToString("O", CultureInfo.InvariantCulture))
		};
		claims.AddRange(credential.Permissions.Select(permission => new Claim(RemoteAccessPolicies.PermissionClaim, permission)));
		var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
		return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
	}

	protected override Task HandleChallengeAsync(AuthenticationProperties properties)
	{
		Response.Headers.WWWAuthenticate = "Bearer";
		return Results.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "authentication_required",
			extensions: new Dictionary<string, object?> { ["code"] = "authentication_required" }).ExecuteAsync(Context);
	}

	protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
		Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "permission_denied",
			extensions: new Dictionary<string, object?> { ["code"] = "permission_denied" }).ExecuteAsync(Context);

	private ResearcherCredential? FindCredential(string token, DateTime nowUtc)
	{
		byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
		ResearcherCredential? match = null;
		foreach (ResearcherCredential credential in profile.Credentials)
		{
			bool matches = CryptographicOperations.FixedTimeEquals(hash, credential.TokenHash);
			if (matches && credential.ExpiresAtUtc > nowUtc)
			{
				match = credential;
			}
		}
		return match;
	}
}
