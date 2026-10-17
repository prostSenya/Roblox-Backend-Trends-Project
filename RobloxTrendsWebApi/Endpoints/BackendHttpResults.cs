using Roblox.Trends.Application;

namespace Roblox.Trends.Api.Endpoints;

internal static class BackendHttpResults
{
	public static IResult From<T>(BackendResult<T> result, string? acceptedLocation = null) where T : class => result.Kind switch
	{
		_ when result.ErrorCode == "analysis_options_not_supported" => Invalid("analysis", "Use periods 7d, 14d or 30d, a configured source, and priority low, normal or high."),
		_ when result.ErrorCode is "invalid_external_collection_request" or "source_not_supported" => Invalid("source", "Provide a supported source and a valid bounded collection request."),
		BackendResultKind.Success when acceptedLocation is not null => Results.Accepted(acceptedLocation, result.Value),
		BackendResultKind.Success => Results.Ok(result.Value),
		BackendResultKind.Invalid => Results.ValidationProblem(new Dictionary<string, string[]>
		{
			["classification"] = [result.ErrorCode ?? "classification_request_invalid"]
		}),
		BackendResultKind.Conflict => Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "The classification cannot be changed from this state.",
			extensions: new Dictionary<string, object?> { ["code"] = result.ErrorCode ?? "classification_conflict" }),
		BackendResultKind.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Resource not found.",
			extensions: new Dictionary<string, object?> { ["code"] = "not_found" }),
		_ => Unavailable(result.ErrorCode ?? "backend_unavailable")
	};

	public static IResult Unavailable(string code) => Results.Problem(
		statusCode: StatusCodes.Status503ServiceUnavailable,
		title: "Backend capability is unavailable.",
		detail: "The requested capability is currently unavailable. See code for the reason. This request has not been accepted for processing.",
		extensions: new Dictionary<string, object?> { ["code"] = code });

	public static IResult Invalid(string key, string message) => Results.ValidationProblem(
		new Dictionary<string, string[]> { [key] = [message] });
}
