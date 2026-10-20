using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261019180000_DiscoveryPathReplay")]
public sealed class DiscoveryPathReplay : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE discovery_work_items ADD COLUMN base_continuations_json jsonb;
            ALTER TABLE discovery_work_paths ADD COLUMN propagated_at_utc timestamptz;
            -- Earlier candidate adapters did not persist continuation templates. Existing
            -- completed pages cannot be replayed without refetching, so mark their paths
            -- explicitly as propagated; all newly completed pages store templates.
            UPDATE discovery_work_paths p
            SET propagated_at_utc = statement_timestamp()
            FROM discovery_work_items i
            WHERE i.work_id = p.work_id AND i.status IN ('completed','partial');
            CREATE INDEX ix_discovery_work_paths_pending_replay
            ON discovery_work_paths(work_id, path_key) WHERE propagated_at_utc IS NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP INDEX ix_discovery_work_paths_pending_replay;
            ALTER TABLE discovery_work_paths DROP COLUMN propagated_at_utc;
            ALTER TABLE discovery_work_items DROP COLUMN base_continuations_json;
            """);
    }
}
