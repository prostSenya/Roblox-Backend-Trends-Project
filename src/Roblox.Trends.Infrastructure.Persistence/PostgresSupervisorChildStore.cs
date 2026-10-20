using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Only invoked by an opt-in process which starts and owns the child Processes.
/// Owner pulses refresh presence within the retained row's fixed 45-day lifetime.
/// An expired matching row preserves all evidence and expiry until cleanup allows a fresh insert.
/// A dead owner never attests missing children.</summary>
public sealed class PostgresSupervisorChildStore(TrendsDbContext db) : ISupervisorChildStore
{
	public async Task PulseAsync(SupervisorChildPulse pulse, CancellationToken cancellationToken)
	{
		if (pulse.OwnerId == Guid.Empty || pulse.ChildId == Guid.Empty || pulse.ProcessId <= 0 ||
			pulse.Role is not ("collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
			pulse.SourceId?.Length > 128)
		{
			throw new ArgumentException("Invalid owned child identity.");
		}
		await using var command = await PostgresCommands.CreateAsync(db, """
			INSERT INTO monitoring_supervisor_children
				(child_instance_id,owner_instance_id,role,source_id,process_id,
				 started_at_utc,last_owner_heartbeat_utc,exited_at_utc,owner_stopped_at_utc,expires_at_utc)
			VALUES (@child,@owner,@role,@source,@pid,statement_timestamp(),statement_timestamp(),
				CASE WHEN @exited THEN statement_timestamp() ELSE NULL END,NULL,
				statement_timestamp()+INTERVAL '45 days')
			ON CONFLICT (child_instance_id) DO UPDATE SET
				last_owner_heartbeat_utc=CASE
					WHEN monitoring_supervisor_children.expires_at_utc > clock_timestamp()
					THEN GREATEST(monitoring_supervisor_children.last_owner_heartbeat_utc,EXCLUDED.last_owner_heartbeat_utc)
					ELSE monitoring_supervisor_children.last_owner_heartbeat_utc END,
				exited_at_utc=CASE
					WHEN monitoring_supervisor_children.expires_at_utc > clock_timestamp() AND @exited
					THEN COALESCE(monitoring_supervisor_children.exited_at_utc,
						GREATEST(monitoring_supervisor_children.last_owner_heartbeat_utc,EXCLUDED.exited_at_utc))
					ELSE monitoring_supervisor_children.exited_at_utc END
			WHERE monitoring_supervisor_children.owner_instance_id=@owner
			  AND monitoring_supervisor_children.role=@role
			  AND monitoring_supervisor_children.process_id=@pid
			  AND monitoring_supervisor_children.source_id IS NOT DISTINCT FROM @source
			  AND monitoring_supervisor_children.owner_stopped_at_utc IS NULL
			RETURNING TRUE
			""", cancellationToken, ("child",pulse.ChildId),("owner",pulse.OwnerId),
			("role",pulse.Role),("source",pulse.SourceId),("pid",pulse.ProcessId),
			("exited",pulse.ProcessExited));
		// Recheck identity/stopped state on the locked tuple after waits. An expired matching
		// row returns success without renewing evidence, so retention does not stop live children.
		if (await command.ExecuteScalarAsync(cancellationToken) is not true)
		{
			throw new InvalidOperationException("Supervisor child identity was reused or owner stopped.");
		}
	}

	public async Task StopOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
	{
		if (ownerId == Guid.Empty)
		{
			throw new ArgumentException("Invalid supervisor owner.");
		}
		await using var command = await PostgresCommands.CreateAsync(db, """
			UPDATE monitoring_supervisor_children
			   SET owner_stopped_at_utc=GREATEST(statement_timestamp(),last_owner_heartbeat_utc)
			 WHERE owner_instance_id=@owner AND owner_stopped_at_utc IS NULL
			   AND expires_at_utc > clock_timestamp()
			""", cancellationToken, ("owner",ownerId));
		await command.ExecuteNonQueryAsync(cancellationToken);
	}
}
