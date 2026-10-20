using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020234500_WorkerHeartbeats")]
public sealed class WorkerHeartbeats : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE monitoring_worker_heartbeats (
                instance_id uuid PRIMARY KEY,
                role varchar(32) NOT NULL CHECK (role IN ('collection','scheduler','cleanup','analysis','export')),
                source_id varchar(128),
                started_at_utc timestamptz NOT NULL,
                last_heartbeat_utc timestamptz NOT NULL,
                last_successful_cycle_utc timestamptz,
                last_successful_work_utc timestamptz,
                last_error_code varchar(64),
                stopped_at_utc timestamptz,
                expires_at_utc timestamptz NOT NULL,
                CONSTRAINT ck_worker_heartbeat_bounds CHECK (
                    started_at_utc <= last_heartbeat_utc
                    AND expires_at_utc > last_heartbeat_utc
                    AND expires_at_utc <= last_heartbeat_utc + INTERVAL '1080 hours'
                    AND (stopped_at_utc IS NULL OR stopped_at_utc >= last_heartbeat_utc)
                )
            );
            CREATE INDEX ix_worker_heartbeat_browse ON monitoring_worker_heartbeats(role,source_id,instance_id);
            CREATE INDEX ix_worker_heartbeat_expiry ON monitoring_worker_heartbeats(expires_at_utc);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE monitoring_worker_heartbeats;");
    }
}
