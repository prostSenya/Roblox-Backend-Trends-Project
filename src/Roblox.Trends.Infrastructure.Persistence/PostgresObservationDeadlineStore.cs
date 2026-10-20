using Microsoft.Extensions.Configuration;
using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>Opt-in persisted observation obligations, created only from real
/// successfully enqueued jobs and protected by the scheduler's transaction.</summary>
public sealed class PostgresObservationDeadlineStore(TrendsDbContext db, IConfiguration config)
    : IObservationDeadlineStore
{
    public async Task RecordScheduledAsync(Guid jobId, long universeId, string scheduleSource,
        CancellationToken cancellationToken)
    {
        if (!config.GetValue<bool>("Monitoring:ObservationDeadlines:Enabled")) return;
        int grace = config.GetValue<int?>("Monitoring:ObservationDeadlines:GraceMinutes") ?? 120;
        if (grace is < 30 or > 1440 || jobId == Guid.Empty || universeId <= 0 ||
            scheduleSource is not ("charts" or "candidate"))
            throw new ArgumentException("Invalid measurement obligation configuration or identity.");
        await using var command = await PostgresCommands.CreateAsync(db, """
            INSERT INTO monitoring_observation_deadlines
              (job_id,universe_id,schedule_source,created_at_utc,due_at_utc,expires_at_utc)
            SELECT job_id,@universe,@origin,statement_timestamp(),
                   GREATEST(available_at_utc,statement_timestamp()) + @grace * INTERVAL '1 minute',
                   statement_timestamp()+INTERVAL '45 days'
            FROM jobs
            WHERE job_id=@job AND job_type='collection' AND source_id='roblox'
              AND status IN ('queued','running','completed') AND expires_at_utc > statement_timestamp()
            ON CONFLICT (job_id) DO NOTHING
            """, cancellationToken, ("job",jobId),("universe",universeId),
            ("origin",scheduleSource),("grace",grace));
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            // A stable job ID may be an idempotent retry by the same scheduler;
            // a mismatched identity is not an acceptable successful obligation.
            await using var verify = await PostgresCommands.CreateAsync(db, """
                SELECT EXISTS(SELECT 1 FROM monitoring_observation_deadlines
                    WHERE job_id=@job AND universe_id=@universe AND schedule_source=@origin)
                """, cancellationToken,("job",jobId),("universe",universeId),("origin",scheduleSource));
            if (await verify.ExecuteScalarAsync(cancellationToken) is not true)
                throw new InvalidOperationException("Missing or conflicting observation obligation job.");
        }
    }
}
