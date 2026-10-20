using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261019233000_SchedulerControl")]
public sealed class SchedulerControl : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE scheduler_control (
                id smallint PRIMARY KEY CHECK (id = 1),
                charts_discovery_enabled boolean NOT NULL,
                charts_measurements_enabled boolean NOT NULL,
                candidate_monitoring_enabled boolean NOT NULL,
                catalog_maintenance_enabled boolean NOT NULL,
                revision bigint NOT NULL CHECK (revision >= 0),
                updated_at_utc timestamptz NOT NULL
            );
            INSERT INTO scheduler_control VALUES (1, TRUE, TRUE, TRUE, TRUE, 0, statement_timestamp());
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE scheduler_control;");
}
