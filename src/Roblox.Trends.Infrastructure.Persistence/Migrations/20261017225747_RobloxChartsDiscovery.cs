using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RobloxChartsDiscovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "roblox_discovery_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    unique_game_count = table.Column<int>(type: "integer", nullable: false),
                    content_json = table.Column<string>(type: "jsonb", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_roblox_discovery_runs", x => x.id);
                    table.CheckConstraint("ck_roblox_discovery_runs_bounds", "unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 2097152 AND started_at_utc <= completed_at_utc");
                    table.CheckConstraint("ck_roblox_discovery_runs_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.CheckConstraint("ck_roblox_discovery_runs_status", "status IN ('completed', 'partial', 'unavailable')");
                });

            migrationBuilder.CreateIndex(
                name: "IX_roblox_discovery_runs_completed_at_utc_id",
                table: "roblox_discovery_runs",
                columns: new[] { "completed_at_utc", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_roblox_discovery_runs_expires_at_utc",
                table: "roblox_discovery_runs",
                column: "expires_at_utc");

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_roblox_discovery_run_update() RETURNS trigger LANGUAGE plpgsql AS $immutable$
                BEGIN
                    RAISE EXCEPTION 'Roblox discovery runs are immutable' USING ERRCODE = '23514';
                END;
                $immutable$;
                CREATE TRIGGER roblox_discovery_runs_immutable BEFORE UPDATE ON roblox_discovery_runs
                    FOR EACH ROW EXECUTE FUNCTION reject_roblox_discovery_run_update();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "roblox_discovery_runs");
            migrationBuilder.Sql("DROP FUNCTION reject_roblox_discovery_run_update();");
        }
    }
}
