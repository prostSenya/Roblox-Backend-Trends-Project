using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Only invoked by an opt-in process which starts and owns the child Processes.
/// The owner pulse is continuously refreshed; a dead owner never attests missing children.</summary>
public sealed class PostgresSupervisorChildStore(TrendsDbContext db) : ISupervisorChildStore
{
    public async Task PulseAsync(SupervisorChildPulse pulse, CancellationToken cancellationToken)
    {
        if (pulse.OwnerId == Guid.Empty || pulse.ChildId == Guid.Empty || pulse.ProcessId <= 0 ||
            pulse.Role is not ("collection" or "scheduler" or "cleanup" or "analysis" or "export") ||
            pulse.SourceId?.Length > 128)
            throw new ArgumentException("Invalid owned child identity.");
        await using var command = await PostgresCommands.CreateAsync(db, """
            INSERT INTO monitoring_supervisor_children
                (child_instance_id,owner_instance_id,role,source_id,process_id,
                 started_at_utc,last_owner_heartbeat_utc,exited_at_utc,owner_stopped_at_utc,expires_at_utc)
            VALUES (@child,@owner,@role,@source,@pid,statement_timestamp(),statement_timestamp(),
                CASE WHEN @exited THEN statement_timestamp() ELSE NULL END,NULL,
                statement_timestamp()+INTERVAL '45 days')
            ON CONFLICT (child_instance_id) DO UPDATE SET
                last_owner_heartbeat_utc=statement_timestamp(),
                exited_at_utc=CASE WHEN @exited
                    THEN COALESCE(monitoring_supervisor_children.exited_at_utc,statement_timestamp())
                    ELSE monitoring_supervisor_children.exited_at_utc END,
                expires_at_utc=statement_timestamp()+INTERVAL '45 days'
            WHERE monitoring_supervisor_children.owner_instance_id=@owner
              AND monitoring_supervisor_children.role=@role
              AND monitoring_supervisor_children.process_id=@pid
              AND monitoring_supervisor_children.source_id IS NOT DISTINCT FROM @source
              AND monitoring_supervisor_children.owner_stopped_at_utc IS NULL
            """, cancellationToken, ("child",pulse.ChildId),("owner",pulse.OwnerId),
            ("role",pulse.Role),("source",pulse.SourceId),("pid",pulse.ProcessId),
            ("exited",pulse.ProcessExited));
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("Supervisor child identity was reused or owner stopped.");
    }

    public async Task StopOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        if (ownerId == Guid.Empty) throw new ArgumentException("Invalid supervisor owner.");
        await using var command = await PostgresCommands.CreateAsync(db, """
            UPDATE monitoring_supervisor_children
               SET owner_stopped_at_utc=statement_timestamp(),
                   last_owner_heartbeat_utc=statement_timestamp(),
                   expires_at_utc=statement_timestamp()+INTERVAL '45 days'
             WHERE owner_instance_id=@owner AND owner_stopped_at_utc IS NULL
            """, cancellationToken, ("owner",ownerId));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
