using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261021120000_ReportListIndex")]
public sealed class ReportListIndex : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.CreateIndex(
		name: "ix_analysis_snapshots_created_at_utc_snapshot_id", table: "analysis_snapshots", columns: ["created_at_utc", "snapshot_id"]);

	protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropIndex(
		name: "ix_analysis_snapshots_created_at_utc_snapshot_id", table: "analysis_snapshots");
}
