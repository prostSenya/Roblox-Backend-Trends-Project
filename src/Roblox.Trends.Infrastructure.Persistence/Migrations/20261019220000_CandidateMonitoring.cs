using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261019220000_CandidateMonitoring")]
public sealed class CandidateMonitoring : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE candidate_monitor_snapshots (
                id uuid PRIMARY KEY,
                universe_id bigint NOT NULL CHECK (universe_id > 0),
                mode varchar(16) NOT NULL CHECK (mode IN ('active', 'reserve', 'probe', 'charts')),
                reason varchar(96) NOT NULL,
                qualification_status varchar(32) NOT NULL,
                qualification_policy_version varchar(96) NOT NULL,
                mode_since_utc timestamptz NOT NULL,
                persisted_at_utc timestamptz NOT NULL,
                next_due_at_utc timestamptz NOT NULL,
                expires_at_utc timestamptz NOT NULL,
                CONSTRAINT ck_candidate_monitor_retention CHECK (
                    expires_at_utc > persisted_at_utc
                    AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
                CONSTRAINT ck_candidate_monitor_clock CHECK (
                    mode_since_utc <= persisted_at_utc AND next_due_at_utc > persisted_at_utc)
            );
            CREATE INDEX ix_candidate_monitor_latest
                ON candidate_monitor_snapshots(universe_id, persisted_at_utc DESC, id DESC);
            CREATE INDEX ix_candidate_monitor_expiry ON candidate_monitor_snapshots(expires_at_utc);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE candidate_monitor_snapshots;");
    }
}
