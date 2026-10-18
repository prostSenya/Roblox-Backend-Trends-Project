using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

/// <summary>Raises the JSON envelope limit without mutating or replacing existing immutable runs.</summary>
public partial class RobloxChartsDiscoveryPayloadBound : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
			ALTER TABLE roblox_discovery_runs DROP CONSTRAINT ck_roblox_discovery_runs_bounds;
			ALTER TABLE roblox_discovery_runs ADD CONSTRAINT ck_roblox_discovery_runs_bounds
				CHECK (unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 20971520 AND started_at_utc <= completed_at_utc);
			""");
	}

	protected override void Down(MigrationBuilder migrationBuilder)
	{
		// An explicit downgrade requires already stored runs to fit the former bound.
		migrationBuilder.Sql("""
			ALTER TABLE roblox_discovery_runs DROP CONSTRAINT ck_roblox_discovery_runs_bounds;
			ALTER TABLE roblox_discovery_runs ADD CONSTRAINT ck_roblox_discovery_runs_bounds
				CHECK (unique_game_count BETWEEN 0 AND 2000 AND octet_length(content_json::text) <= 2097152 AND started_at_utc <= completed_at_utc);
			""");
	}
}
