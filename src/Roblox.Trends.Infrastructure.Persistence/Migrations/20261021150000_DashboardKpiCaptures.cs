using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DashboardKpiCaptures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dashboard_captures",
                columns: table => new
                {
                    day_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    policy_version = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    completed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    content_json = table.Column<string>(type: "jsonb", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboard_captures", x => new { x.policy_version, x.day_utc });
                    table.CheckConstraint("ck_dashboard_captures_bounds", "(date_trunc('day', day_utc AT TIME ZONE 'UTC') AT TIME ZONE 'UTC') = day_utc\r\nAND started_at_utc >= day_utc + interval '5 minutes'\r\nAND completed_at_utc >= started_at_utc AND completed_at_utc < day_utc + interval '24 hours'\r\nAND octet_length(content_json::text) <= 32768");
                    table.CheckConstraint("ck_dashboard_captures_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateIndex(
                name: "IX_dashboard_captures_day_utc",
                table: "dashboard_captures",
                column: "day_utc");

            migrationBuilder.CreateIndex(
                name: "IX_dashboard_captures_expires_at_utc",
                table: "dashboard_captures",
                column: "expires_at_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dashboard_captures");
        }
    }
}
