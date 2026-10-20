using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>A heartbeat belongs to a single process incarnation, never to its PID.
/// Each retained row expires 45 days after its first insert; pulses and graceful stop never extend it.</summary>
public sealed class PostgresWorkerHeartbeatStore(TrendsDbContext db) : IWorkerHeartbeatStore
{
	public async Task PulseAsync(WorkerHeartbeatPulse pulse, CancellationToken cancellationToken)
	{
		if (pulse.InstanceId == Guid.Empty || pulse.StartedAtUtc.Kind != DateTimeKind.Utc ||
			pulse.Role is not ("collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
			pulse.SourceId?.Length > 128 || pulse.LastErrorCode?.Length > 64)
		{
			throw new ArgumentException("Invalid worker heartbeat identity or evidence.");
		}

		// Only a new INSERT starts retention; UPDATE cannot revive stopped or expired evidence.
		await using var command = await PostgresCommands.CreateAsync(db, """
			INSERT INTO monitoring_worker_heartbeats
			  (instance_id,role,source_id,started_at_utc,last_heartbeat_utc,
			   last_successful_cycle_utc,last_successful_work_utc,last_error_code,
			   stopped_at_utc,expires_at_utc)
			VALUES (@id,@role,@source,LEAST(@started,statement_timestamp()),statement_timestamp(),
					@cycle,@work,@error,NULL,statement_timestamp()+INTERVAL '1080 hours')
			ON CONFLICT (instance_id) DO UPDATE SET
				last_heartbeat_utc=EXCLUDED.last_heartbeat_utc,
				last_successful_cycle_utc=EXCLUDED.last_successful_cycle_utc,
				last_successful_work_utc=EXCLUDED.last_successful_work_utc,
				last_error_code=EXCLUDED.last_error_code
			WHERE monitoring_worker_heartbeats.stopped_at_utc IS NULL
			  AND monitoring_worker_heartbeats.expires_at_utc > clock_timestamp()
			  AND monitoring_worker_heartbeats.last_heartbeat_utc <= EXCLUDED.last_heartbeat_utc
			""", cancellationToken, ("id", pulse.InstanceId), ("role", pulse.Role),
			("source", pulse.SourceId), ("started", pulse.StartedAtUtc),
			("cycle", pulse.LastSuccessfulCycleUtc), ("work", pulse.LastSuccessfulWorkUtc),
			("error", pulse.LastErrorCode));
		await command.ExecuteNonQueryAsync(cancellationToken);
	}

	public async Task StopAsync(Guid instanceId, CancellationToken cancellationToken)
	{
		await using var command = await PostgresCommands.CreateAsync(db, """
			UPDATE monitoring_worker_heartbeats
			SET stopped_at_utc=GREATEST(statement_timestamp(),last_heartbeat_utc)
			WHERE instance_id=@id AND stopped_at_utc IS NULL
			  AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("id", instanceId));
		await command.ExecuteNonQueryAsync(cancellationToken);
	}
}
