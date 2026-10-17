using Microsoft.EntityFrameworkCore;

namespace Roblox.Trends.Infrastructure.Persistence;

internal static class JobFence
{
	public static async Task<bool> LockAsync(TrendsDbContext db, Guid jobId, Guid leaseToken, CancellationToken cancellationToken)
	{
		if (db.Database.CurrentTransaction is null)
		{
			throw new InvalidOperationException("A fenced operation requires an active transaction.");
		}
		await using var rowLock = await PostgresCommands.CreateAsync(db,
			"SELECT job_id FROM jobs WHERE job_id = @id FOR UPDATE", cancellationToken, ("id", jobId));
		if (await rowLock.ExecuteScalarAsync(cancellationToken) is not Guid)
		{
			return false;
		}
		// statement_timestamp would retain a time from before a potentially long lock wait.
		await using var command = await PostgresCommands.CreateAsync(db, """
			SELECT job_id FROM jobs WHERE job_id = @id AND lease_token = @token AND status = 'running'
			    AND lease_until_utc > clock_timestamp() AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("id", jobId), ("token", leaseToken));
		return await command.ExecuteScalarAsync(cancellationToken) is Guid;
	}
}
