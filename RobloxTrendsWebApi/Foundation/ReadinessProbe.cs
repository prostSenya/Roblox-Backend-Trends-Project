using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Infrastructure.Persistence;

namespace Roblox.Trends.Api.Foundation;

internal interface IReadinessProbe
{
	Task<string?> GetErrorAsync(CancellationToken cancellationToken);
}

internal sealed class UnconfiguredReadinessProbe : IReadinessProbe
{
	public Task<string?> GetErrorAsync(CancellationToken cancellationToken) => Task.FromResult<string?>("persistence_not_configured");
}

internal sealed class PostgresReadinessProbe(TrendsDbContext db, ILogger<PostgresReadinessProbe> logger) : IReadinessProbe
{
	public async Task<string?> GetErrorAsync(CancellationToken cancellationToken)
	{
		try
		{
			if (await db.Database.CanConnectAsync(cancellationToken) == false)
			{
				return "persistence_unavailable";
			}

			return (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any() ? "migrations_pending" : null;
		}
		catch (Exception exception) when (exception is not OperationCanceledException)
		{
			logger.LogWarning("Readiness database check failed with {ExceptionType}", exception.GetType().Name);
			return "persistence_unavailable";
		}
	}
}
