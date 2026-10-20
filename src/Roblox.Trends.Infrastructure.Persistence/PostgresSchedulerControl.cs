using Roblox.Trends.Application.Monitoring;

namespace Roblox.Trends.Infrastructure.Persistence;

/// <summary>One row shared by all scheduler processes; optimistic revision prevents lost UI writes.</summary>
public sealed class PostgresSchedulerControl(TrendsDbContext db) : ISchedulerControlStore
{
    public async Task<SchedulerControlState> ReadAsync(CancellationToken cancellationToken)
    {
        await using var command = await PostgresCommands.CreateAsync(db, """
            SELECT charts_discovery_enabled, charts_measurements_enabled,
                   candidate_monitoring_enabled, catalog_maintenance_enabled,
                   revision, updated_at_utc
            FROM scheduler_control WHERE id = 1
            """, cancellationToken);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException("scheduler_control_not_initialized");
        return Read(reader);
    }

    public async Task<SchedulerControlState?> TryUpdateAsync(SchedulerControlUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.ExpectedRevision < 0)
            throw new ArgumentOutOfRangeException(nameof(update));
        await using var command = await PostgresCommands.CreateAsync(db, """
            UPDATE scheduler_control SET
                charts_discovery_enabled = @discovery,
                charts_measurements_enabled = @measurements,
                candidate_monitoring_enabled = @candidates,
                catalog_maintenance_enabled = @maintenance,
                revision = revision + 1, updated_at_utc = statement_timestamp()
            WHERE id = 1 AND revision = @revision
            RETURNING charts_discovery_enabled, charts_measurements_enabled,
                      candidate_monitoring_enabled, catalog_maintenance_enabled,
                      revision, updated_at_utc
            """, cancellationToken,
            ("discovery", update.ChartsDiscoveryEnabled),
            ("measurements", update.ChartsMeasurementsEnabled),
            ("candidates", update.CandidateMonitoringEnabled),
            ("maintenance", update.CatalogMaintenanceEnabled),
            ("revision", update.ExpectedRevision));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    private static SchedulerControlState Read(System.Data.Common.DbDataReader reader) => new(
        reader.GetBoolean(0), reader.GetBoolean(1), reader.GetBoolean(2),
        reader.GetBoolean(3), reader.GetInt64(4), reader.GetDateTime(5));
}
