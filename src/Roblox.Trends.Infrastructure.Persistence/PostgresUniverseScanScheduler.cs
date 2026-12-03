using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Roblox.Trends.Application.Discovery;
using Roblox.Trends.Application.Jobs;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>One durable batch at a time. Progress and finite missing-ID rechecks use retained job facts.</summary>
public sealed class PostgresUniverseScanScheduler(TrendsDbContext db, IJobQueue queue, TimeProvider clock)
	: IUniverseScanScheduler
{
	private const long LockKey = 1800262026L;
	private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

	public async Task<UniverseScanScheduleOutcome> RunOnceAsync(UniverseScanOptions options, CancellationToken cancellationToken)
	{
		options.Validate();
		if (!options.Enabled)
		{
			return new(false, "disabled");
		}
		DateTime now = clock.GetUtcNow().UtcDateTime;
		DateTime day = now.Date;
		await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
		await using (var acquire = await PostgresCommands.CreateAsync(db,
			"SELECT pg_try_advisory_xact_lock(@key)", cancellationToken, ("key", LockKey)))
		{
			if (await acquire.ExecuteScalarAsync(cancellationToken) is not true)
			{
				return new(false, "scheduler_busy");
			}
		}
		await using (var pending = await PostgresCommands.CreateAsync(db, """
			SELECT EXISTS (SELECT 1 FROM jobs WHERE job_type='universe_scan' AND source_id='roblox'
			    AND status IN ('queued','running') AND expires_at_utc > clock_timestamp())
			""", cancellationToken))
		{
			if (await pending.ExecuteScalarAsync(cancellationToken) is true)
			{
				return new(false, "batch_pending");
			}
		}

		int forwardCount;
		int recheckCount;
		await using (var count = await PostgresCommands.CreateAsync(db, """
			SELECT COUNT(*) FILTER (WHERE payload_json->>'isRecheck'='false')::int,
			    COUNT(*) FILTER (WHERE payload_json->>'isRecheck'='true')::int
			FROM jobs WHERE job_type='universe_scan' AND source_id='roblox'
			    AND payload_json->>'scanDayUtc'=@day AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("day", JsonSerializer.Serialize(day, s_json).Trim('"'))))
		await using (var reader = await count.ExecuteReaderAsync(cancellationToken))
		{
			await reader.ReadAsync(cancellationToken);
			forwardCount = reader.GetInt32(0);
			recheckCount = reader.GetInt32(1);
		}

		UniverseScanJobPayload? request = recheckCount < options.MaximumRecheckBatchesPerDay
			? await FindRecheckAsync(now, day, options.RecheckDays, cancellationToken) : null;
		if (request is null)
		{
			if (forwardCount >= options.MaximumBatchesPerDay)
			{
				return new(false, "daily_forward_limit");
			}
			request = await NextForwardAsync(options, day, cancellationToken);
			if (request is null)
			{
				return new(false, "tail_paused_or_seed_missing");
			}
		}
		request.Validate();
		string payload = JsonSerializer.Serialize(request, s_json);
		Guid id = new(SHA256.HashData(Encoding.UTF8.GetBytes($"{UniverseScanJobPayload.Version}:{payload}"))[..16]);
		await using (var existing = await PostgresCommands.CreateAsync(db,
			"SELECT status FROM jobs WHERE job_id=@id AND expires_at_utc > clock_timestamp()",
			cancellationToken, ("id", id)))
		{
			if (await existing.ExecuteScalarAsync(cancellationToken) is string status)
			{
				return new(false, status == "failed" ? "failed_batch_waits_next_day" : "batch_already_attempted", id);
			}
		}
		// FIFO within the statistics priority permits discovery to progress without jumping
		// ahead of already queued statistics. The provider gate and daily caps still apply.
		await queue.EnqueueAsync(new JobRequest(UniverseScanJobPayload.JobType, payload,
			"roblox", Priority: 2, JobId: id), cancellationToken);
		await transaction.CommitAsync(cancellationToken);
		return new(true, request.IsRecheck ? "recheck_staged" : "forward_staged", id);
	}

	private async Task<UniverseScanJobPayload?> NextForwardAsync(UniverseScanOptions options, DateTime day,
		CancellationToken cancellationToken)
	{
		long? knownMaximum = await ReadKnownMaximumAsync(cancellationToken);
		UniverseScanJobPayload? previous = null;
		UniverseScanCheckpoint? checkpoint = null;
		await using (var latest = await PostgresCommands.CreateAsync(db, """
			SELECT payload_json::text,checkpoint_json::text FROM jobs
			WHERE job_type='universe_scan' AND source_id='roblox' AND status='completed'
			    AND payload_json->>'isRecheck'='false' AND checkpoint_json IS NOT NULL
			    AND expires_at_utc > clock_timestamp()
			ORDER BY finished_at_utc DESC,job_id DESC LIMIT 1
			""", cancellationToken))
		await using (var reader = await latest.ExecuteReaderAsync(cancellationToken))
		{
			if (await reader.ReadAsync(cancellationToken))
			{
				previous = JsonSerializer.Deserialize<UniverseScanJobPayload>(reader.GetString(0), s_json);
				checkpoint = JsonSerializer.Deserialize<UniverseScanCheckpoint>(reader.GetString(1), s_json);
			}
		}
		long lastFound;
		long next;
		int empty = 0;
		if (previous is not null && checkpoint is not null)
		{
			previous.Validate();
			lastFound = checkpoint.LastFoundUniverseId;
			if (previous.ScanDayUtc == day)
			{
				if (checkpoint.ConsecutiveEmptyBatches >= options.EmptyBatchesBeforePause
					&& checkpoint.NextUniverseId > (knownMaximum ?? 0))
				{
					return null;
				}
				next = checkpoint.NextUniverseId;
				empty = checkpoint.ConsecutiveEmptyBatches;
			}
			else
			{
				// A separately discovered upper ID proves that a long gap is not the tail.
				// Keep traversing every numeric range across days, bounded by the daily cap.
				next = checkpoint.NextUniverseId <= (knownMaximum ?? 0)
					? checkpoint.NextUniverseId : checked(lastFound + 1);
			}
		}
		else
		{
			// Freeze the first durable attempt even if it failed before producing a
			// checkpoint. A newer catalog maximum must not skip that original range.
			UniverseScanJobPayload? initial = null;
			await using (var attempt = await PostgresCommands.CreateAsync(db, """
				SELECT payload_json::text FROM jobs
				WHERE job_type='universe_scan' AND source_id='roblox'
				    AND payload_json->>'isRecheck'='false' AND expires_at_utc > clock_timestamp()
				ORDER BY persisted_at_utc, job_id LIMIT 1
				""", cancellationToken))
			{
				if (await attempt.ExecuteScalarAsync(cancellationToken) is string payload)
				{
					initial = JsonSerializer.Deserialize<UniverseScanJobPayload>(payload, s_json);
					initial?.Validate();
				}
			}
			long? seed = initial?.LastFoundUniverseId ?? options.StartingUniverseId ?? knownMaximum;
			if (seed is null || seed <= 0 || seed >= long.MaxValue - 50)
			{
				return null;
			}
			lastFound = seed.Value;
			next = initial?.UniverseIds[0] ?? seed.Value + 1;
		}
		if (next <= 0 || next > long.MaxValue - UniverseScanJobPayload.MaximumBatchSize)
		{
			return null;
		}
		return new(Enumerable.Range(0, UniverseScanJobPayload.MaximumBatchSize).Select(offset => next + offset).ToArray(),
			day, lastFound, empty);
	}

	private async Task<long?> ReadKnownMaximumAsync(CancellationToken cancellationToken)
	{
		await using var latestId = await PostgresCommands.CreateAsync(db, """
			SELECT MAX(universe_id) FROM (
			    SELECT universe_id FROM discovery_origins WHERE expires_at_utc > clock_timestamp()
			    UNION ALL SELECT universe_id FROM games WHERE expires_at_utc > clock_timestamp()
			) ids
			""", cancellationToken);
		object? value = await latestId.ExecuteScalarAsync(cancellationToken);
		return value is long id ? id : null;
	}

	private async Task<UniverseScanJobPayload?> FindRecheckAsync(DateTime now, DateTime day, int recheckDays,
		CancellationToken cancellationToken)
	{
		Guid? originalId = null;
		long[] missing = [];
		await using (var command = await PostgresCommands.CreateAsync(db, """
			SELECT original.job_id,
			    ARRAY(SELECT value::bigint FROM jsonb_array_elements_text(original.checkpoint_json->'missingUniverseIds')
			        WHERE NOT EXISTS (SELECT 1 FROM discovery_origins found WHERE found.universe_id=value::bigint
			            AND found.expires_at_utc > clock_timestamp()) ORDER BY value::bigint)
			FROM jobs original
			WHERE original.job_type='universe_scan' AND original.source_id='roblox' AND original.status='completed'
			    AND original.payload_json->>'isRecheck'='false' AND original.expires_at_utc > clock_timestamp()
			    AND original.finished_at_utc >= @since AND original.finished_at_utc < @today
			    AND EXISTS (SELECT 1 FROM jsonb_array_elements_text(original.checkpoint_json->'missingUniverseIds')
			        WHERE NOT EXISTS (SELECT 1 FROM discovery_origins found WHERE found.universe_id=value::bigint
			            AND found.expires_at_utc > clock_timestamp()))
			    AND NOT EXISTS (SELECT 1 FROM jobs retry WHERE retry.job_type='universe_scan' AND retry.source_id='roblox'
			        AND retry.payload_json->>'originalJobId'=original.job_id::text
			        AND retry.payload_json->>'scanDayUtc'=@day AND retry.expires_at_utc > clock_timestamp())
			ORDER BY original.finished_at_utc,original.job_id LIMIT 1
			""", cancellationToken, ("since", now.AddDays(-recheckDays)), ("today", day),
			("day", JsonSerializer.Serialize(day, s_json).Trim('"'))))
		await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
		{
			if (await reader.ReadAsync(cancellationToken))
			{
				originalId = reader.GetGuid(0);
				missing = reader.GetFieldValue<long[]>(1);
			}
		}
		return originalId.HasValue && missing.Length > 0
			? new(missing, day, missing[0], 0, true, originalId.Value) : null;
	}
}
