using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace Roblox.Trends.Api.Foundation;

internal sealed class BackendExceptionHandler(ILogger<BackendExceptionHandler> logger) : IExceptionHandler
{
	public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
	{
		if (IsPersistenceFailure(exception) == false)
		{
			return false;
		}

		logger.LogWarning("Persistence request failed with {ExceptionType}; trace {TraceId}", exception.GetType().Name, context.TraceIdentifier);
		await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
			title: "Persistent storage is unavailable.",
			extensions: new Dictionary<string, object?> { ["code"] = "persistence_unavailable", ["traceId"] = context.TraceIdentifier })
			.ExecuteAsync(context);
		return true;
	}

	private static bool IsPersistenceFailure(Exception exception)
	{
		for (Exception? current = exception; current is not null; current = current.InnerException)
		{
			if (current is NpgsqlException)
			{
				return true;
			}
		}
		return false;
	}
}
