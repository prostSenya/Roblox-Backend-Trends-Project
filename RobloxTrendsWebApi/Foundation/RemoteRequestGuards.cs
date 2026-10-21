using Roblox.Trends.Contracts;

namespace Roblox.Trends.Api.Foundation;

internal static class RemoteRequestGuards
{
	public const string ContractsHeader = "X-Roblox-Trends-Contracts-Version";
	public const string MinimumConsumerVersion = "1.1.0";
	public const int SupportedContractsMajor = 1;
	public static readonly string ContractsVersion = typeof(BackendCapabilitiesDto).Assembly.GetName().Version?.ToString(3)
		?? throw new InvalidOperationException("Contracts assembly version is unavailable.");

	public static IApplicationBuilder UseRemoteTransportGuard(this IApplicationBuilder app) => app.Use(async (context, next) =>
	{
		if (context.Request.IsHttps == false && context.Request.Path != "/health/live")
		{
			await Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "https_required",
				extensions: new Dictionary<string, object?> { ["code"] = "https_required" }).ExecuteAsync(context);
			return;
		}
		await next(context);
	});

	public static IApplicationBuilder UseConsumerContractGuard(this IApplicationBuilder app) => app.Use(async (context, next) =>
	{
		if (context.Request.Path.StartsWithSegments("/api/v1") && context.Request.Headers.TryGetValue(ContractsHeader, out var values))
		{
			string? value = values.Count == 1 ? values[0] : null;
			string[] parts = value is { Length: > 0 and <= 32 } ? value.Split('.') : [];
			if (parts.Length != 3 || parts.Any(part => part.Length is < 1 or > 9 || part.Any(character => char.IsAsciiDigit(character) == false))
				|| Version.TryParse(value, out Version? version) == false)
			{
				await ProblemAsync(context, 400, "client_contract_version_invalid");
				return;
			}
			if (version.Major != SupportedContractsMajor || version < Version.Parse(MinimumConsumerVersion))
			{
				await ProblemAsync(context, 409, "client_contract_incompatible");
				return;
			}
		}
		await next(context);
	});

	private static Task ProblemAsync(HttpContext context, int statusCode, string code) => Results.Problem(statusCode: statusCode,
		title: code, extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(context);
}
