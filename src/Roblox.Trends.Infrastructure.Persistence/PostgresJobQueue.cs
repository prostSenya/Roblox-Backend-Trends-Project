using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.Persistence;

public sealed class PostgresJobQueue(TrendsDbContext db) : IJobQueue
{
	public async Task<Guid> EnqueueAsync(JobRequest request, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(request);
		ValidateToken(request.JobType, nameof(request.JobType));
		if (request.SourceId is not null)
		{
			ValidateToken(request.SourceId, nameof(request.SourceId));
		}
		ArgumentOutOfRangeException.ThrowIfLessThan(request.MaxAttempts, 1);
		ArgumentOutOfRangeException.ThrowIfGreaterThan(request.MaxAttempts, 100);
		ValidateJson(request.PayloadJson);
		var jobId = request.JobId ?? Guid.NewGuid();
		ArgumentOutOfRangeException.ThrowIfEqual(jobId, Guid.Empty);
		await using var command = await PostgresCommands.CreateAsync(db, """
			INSERT INTO jobs (job_id, job_type, source_id, status, payload_json, priority, attempt_count, max_attempts,
			    available_at_utc, persisted_at_utc, expires_at_utc)
			VALUES (@id, @type, @source, 'queued', @payload::jsonb, @priority, 0, @max,
			    statement_timestamp(), statement_timestamp(), statement_timestamp() + INTERVAL '1080 hours')
			ON CONFLICT (job_id) DO UPDATE SET job_id = EXCLUDED.job_id
			WHERE jobs.expires_at_utc > statement_timestamp() AND jobs.job_type = EXCLUDED.job_type AND jobs.source_id IS NOT DISTINCT FROM EXCLUDED.source_id
			    AND jobs.payload_json = EXCLUDED.payload_json AND jobs.priority = EXCLUDED.priority AND jobs.max_attempts = EXCLUDED.max_attempts
			RETURNING job_id
			""", cancellationToken, ("id", jobId), ("type", request.JobType), ("source", request.SourceId),
			("payload", request.PayloadJson), ("priority", request.Priority), ("max", request.MaxAttempts));
		var result = await command.ExecuteScalarAsync(cancellationToken);
		return result is Guid acceptedId ? acceptedId : throw new InvalidOperationException("Job identity conflicts with an existing request.");
	}

	public async Task<JobLease?> ClaimAsync(string[] allowedJobTypes, string? sourceId, string owner, TimeSpan leaseDuration, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(allowedJobTypes);
		if (allowedJobTypes.Length is < 1 or > 100)
		{
			throw new ArgumentOutOfRangeException(nameof(allowedJobTypes));
		}
		foreach (var type in allowedJobTypes)
		{
			ValidateToken(type, nameof(allowedJobTypes));
		}
		ValidateToken(owner, nameof(owner));
		ValidateLease(leaseDuration);
		if (sourceId is not null)
		{
			ValidateToken(sourceId, nameof(sourceId));
		}

		await using var recover = await PostgresCommands.CreateAsync(db, """
			WITH exhausted AS (
			    SELECT job_id FROM jobs WHERE status = 'running' AND lease_until_utc <= statement_timestamp()
			        AND attempt_count >= max_attempts AND expires_at_utc > statement_timestamp()
			        AND job_type = ANY(@types) AND (@source::text IS NULL OR source_id = @source)
			    ORDER BY lease_until_utc, job_id FOR UPDATE SKIP LOCKED LIMIT 100
			)
			UPDATE jobs SET status = 'failed', error_code = 'attempts_exhausted', finished_at_utc = statement_timestamp(),
			    lease_token = NULL, lease_until_utc = NULL, lease_owner = NULL
			FROM exhausted WHERE jobs.job_id = exhausted.job_id
			""", cancellationToken, ("types", allowedJobTypes), ("source", sourceId));
		await recover.ExecuteNonQueryAsync(cancellationToken);
		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH candidate AS (
			    SELECT job_id FROM jobs
			    WHERE expires_at_utc > statement_timestamp() AND attempt_count < max_attempts
			        AND job_type = ANY(@types) AND (@source::text IS NULL OR source_id = @source)
			        AND ((status = 'queued' AND available_at_utc <= statement_timestamp())
			            OR (status = 'running' AND lease_until_utc <= statement_timestamp()))
			    ORDER BY priority DESC, available_at_utc, job_id FOR UPDATE SKIP LOCKED LIMIT 1
			)
			UPDATE jobs SET status = 'running', lease_owner = @owner, lease_token = @token,
			    lease_until_utc = LEAST(statement_timestamp() + @duration, expires_at_utc),
			    started_at_utc = COALESCE(started_at_utc, statement_timestamp()), attempt_count = attempt_count + 1,
			    error_code = NULL, error_message = NULL
			FROM candidate WHERE jobs.job_id = candidate.job_id
			RETURNING jobs.job_id, job_type, payload_json::text, source_id, lease_token, lease_until_utc, attempt_count, checkpoint_json::text
			""", cancellationToken, ("types", allowedJobTypes), ("source", sourceId), ("owner", owner),
			("token", Guid.NewGuid()), ("duration", leaseDuration));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		if (await reader.ReadAsync(cancellationToken) == false)
		{
			return null;
		}
		return new JobLease(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3),
			reader.GetGuid(4), reader.GetDateTime(5), reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetString(7));
	}


	public async Task<JobLease?> ClaimSpecificAsync(Guid jobId, string jobType, string sourceId,
		string owner, TimeSpan leaseDuration, CancellationToken cancellationToken)
	{
		ArgumentOutOfRangeException.ThrowIfEqual(jobId, Guid.Empty);
		ValidateToken(jobType, nameof(jobType));
		ValidateToken(sourceId, nameof(sourceId));
		ValidateToken(owner, nameof(owner));
		ValidateLease(leaseDuration);
		await using var command = await PostgresCommands.CreateAsync(db, """
			WITH candidate AS (
			    SELECT job_id FROM jobs
			    WHERE job_id=@id AND job_type=@type AND source_id=@source
			      AND expires_at_utc > clock_timestamp() AND attempt_count < max_attempts
			      AND ((status='queued' AND available_at_utc <= clock_timestamp())
			        OR (status='running' AND lease_until_utc <= clock_timestamp()))
			    FOR UPDATE SKIP LOCKED
			)
			UPDATE jobs SET status='running', lease_owner=@owner, lease_token=@token,
			    lease_until_utc=LEAST(clock_timestamp()+@duration,expires_at_utc),
			    started_at_utc=COALESCE(started_at_utc,clock_timestamp()),
			    attempt_count=attempt_count+1, error_code=NULL, error_message=NULL
			FROM candidate WHERE jobs.job_id=candidate.job_id
			RETURNING jobs.job_id, job_type, payload_json::text, source_id,
			    lease_token, lease_until_utc, attempt_count, checkpoint_json::text
			""", cancellationToken, ("id", jobId), ("type", jobType), ("source", sourceId),
			("owner", owner), ("token", Guid.NewGuid()), ("duration", leaseDuration));
		await using var reader = await command.ExecuteReaderAsync(cancellationToken);
		if (!await reader.ReadAsync(cancellationToken))
		{
			return null;
		}
		return new JobLease(reader.GetGuid(0), reader.GetString(1), reader.GetString(2),
			reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetGuid(4), reader.GetDateTime(5),
			reader.GetInt32(6), reader.IsDBNull(7) ? null : reader.GetString(7));
	}

	public async Task<bool> RenewAsync(Guid jobId, Guid leaseToken, TimeSpan leaseDuration, string? checkpointJson, CancellationToken cancellationToken)
	{
		ValidateLease(leaseDuration);
		if (checkpointJson is not null)
		{
			ValidateJson(checkpointJson);
		}
		return await TransitionAsync("lease_until_utc = LEAST(clock_timestamp() + @duration, expires_at_utc), checkpoint_json = COALESCE(@checkpoint::jsonb, checkpoint_json)",
			jobId, leaseToken, cancellationToken, ("duration", leaseDuration), ("checkpoint", checkpointJson));
	}

	public Task<bool> CompleteAsync(Guid jobId, Guid leaseToken, Guid? resultId, CancellationToken cancellationToken) =>
		TransitionAsync("status = 'completed', result_id = @result::uuid, finished_at_utc = statement_timestamp(), lease_token = NULL, lease_until_utc = NULL, lease_owner = NULL",
			jobId, leaseToken, cancellationToken, ("result", resultId));

	public Task<bool> FailOrRetryAsync(Guid jobId, Guid leaseToken, string errorCode, bool retryable, TimeSpan retryDelay, CancellationToken cancellationToken)
	{
		ValidateToken(errorCode, nameof(errorCode));
		if (retryDelay < TimeSpan.Zero || retryDelay > TimeSpan.FromDays(1))
		{
			throw new ArgumentOutOfRangeException(nameof(retryDelay));
		}
		return TransitionAsync("""
			status = CASE WHEN @retry AND attempt_count < max_attempts THEN 'queued' ELSE 'failed' END,
			available_at_utc = statement_timestamp() + @delay, error_code = @error,
			finished_at_utc = CASE WHEN @retry AND attempt_count < max_attempts THEN NULL ELSE statement_timestamp() END,
			lease_token = NULL, lease_until_utc = NULL, lease_owner = NULL
			""", jobId, leaseToken, cancellationToken, ("retry", retryable), ("delay", retryDelay), ("error", errorCode));
	}

	public Task<bool> DeferAsync(Guid jobId, Guid leaseToken, string reason, DateTime retryAtUtc, CancellationToken cancellationToken)
	{
		if (reason != "shared_rate_limited")
		{
			throw new ArgumentException("Only a local shared permit denial can refund a claim.", nameof(reason));
		}
		if (retryAtUtc.Kind != DateTimeKind.Utc || retryAtUtc > DateTime.UtcNow.AddDays(1))
		{
			throw new ArgumentOutOfRangeException(nameof(retryAtUtc));
		}
		return TransitionAsync("""
			status = 'queued', attempt_count = GREATEST(0, attempt_count - 1),
			available_at_utc = LEAST(expires_at_utc, GREATEST(@retry_at, clock_timestamp() + INTERVAL '1 second')),
			error_code = @reason, error_message = NULL, finished_at_utc = NULL,
			lease_token = NULL, lease_until_utc = NULL, lease_owner = NULL
			""", jobId, leaseToken, cancellationToken, ("reason", reason), ("retry_at", retryAtUtc));
	}

	private static void ValidateToken(string value, string parameterName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
		if (value.Length > 128)
		{
			throw new ArgumentOutOfRangeException(parameterName);
		}
	}

	private static void ValidateLease(TimeSpan duration)
	{
		if (duration < TimeSpan.FromSeconds(1) || duration > TimeSpan.FromHours(1))
		{
			throw new ArgumentOutOfRangeException(nameof(duration));
		}
	}

	private static void ValidateJson(string json)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(json);
		if (json.Length > 131072)
		{
			throw new ArgumentOutOfRangeException(nameof(json));
		}
		using var document = JsonDocument.Parse(json);
	}

	private async Task<bool> TransitionAsync(string assignments, Guid jobId, Guid leaseToken, CancellationToken cancellationToken, params (string Name, object? Value)[] parameters)
	{
		await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
		await using var rowLock = await PostgresCommands.CreateAsync(db,
			"SELECT job_id FROM jobs WHERE job_id = @id FOR UPDATE", cancellationToken, ("id", jobId));
		if (await rowLock.ExecuteScalarAsync(cancellationToken) is not Guid)
		{
			return false;
		}
		// A separate statement reads the clock after any row-lock wait has ended.
		await using var command = await PostgresCommands.CreateAsync(db, $"""
			UPDATE jobs SET {assignments}
			WHERE job_id = @id AND lease_token = @token AND status = 'running'
			    AND lease_until_utc > clock_timestamp() AND expires_at_utc > clock_timestamp()
			""", cancellationToken, [("id", jobId), ("token", leaseToken), .. parameters]);
		var changed = await command.ExecuteNonQueryAsync(cancellationToken) == 1;
		if (transaction is not null)
		{
			await transaction.CommitAsync(cancellationToken);
		}
		return changed;
	}
}
