using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261021130000_ControlPlaneRetentionScope")]
public sealed class ControlPlaneRetentionScope : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
		COMMENT ON TABLE scheduler_control IS
		'Technical control-plane singleton, explicitly outside application TTL (approved 2026-10-21). Only enable flags, optimistic revision and technical update time; no application facts or payloads. Cleanup must never reset revision.';
		COMMENT ON TABLE monitoring_event_clock IS
		'Technical commit-order allocation singleton, explicitly outside application TTL (approved 2026-10-21). Only singleton key and last committed allocation counter; no application facts or payloads. Retained monitoring_events still expire within 1080 hours; cleanup must never reset last_id.';
		""");

	protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
		COMMENT ON TABLE scheduler_control IS NULL;
		COMMENT ON TABLE monitoring_event_clock IS NULL;
		""");
}
