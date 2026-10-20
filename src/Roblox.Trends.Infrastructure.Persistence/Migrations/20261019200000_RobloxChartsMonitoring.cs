using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261019200000_RobloxChartsMonitoring")]
public sealed class RobloxChartsMonitoring : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE roblox_chart_tracking_snapshots (
                id uuid PRIMARY KEY,
                universe_id bigint NOT NULL CHECK (universe_id > 0),
                last_top_seen_at_utc timestamptz,
                last_up_seen_at_utc timestamptz,
                first_tracked_at_utc timestamptz NOT NULL,
                persisted_at_utc timestamptz NOT NULL,
                expires_at_utc timestamptz NOT NULL,
                CONSTRAINT ck_roblox_chart_tracking_retention CHECK
                    (expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'),
                CONSTRAINT ck_roblox_chart_tracking_dates CHECK
                    (first_tracked_at_utc <= persisted_at_utc)
            );
            CREATE INDEX ix_roblox_chart_tracking_universe_latest
                ON roblox_chart_tracking_snapshots(universe_id, persisted_at_utc DESC, id DESC);
            CREATE INDEX ix_roblox_chart_tracking_expiry
                ON roblox_chart_tracking_snapshots(expires_at_utc);
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE roblox_chart_tracking_snapshots;");
    }
}
