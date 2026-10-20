using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Roblox.Trends.Infrastructure.Persistence.Migrations;

[DbContext(typeof(TrendsDbContext))]
[Migration("20261020210000_GameDescriptionEvidence")]
public sealed class GameDescriptionEvidence : Migration
{
	protected override void Up(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
		    ALTER TABLE games ADD COLUMN description varchar(4096);
		    ALTER TABLE games ADD COLUMN description_observed_at_utc timestamptz;
		    ALTER TABLE games ADD COLUMN description_provenance varchar(128);
		    ALTER TABLE classifications ADD COLUMN evidence_current boolean NOT NULL DEFAULT TRUE;
		    """);
	}

	protected override void Down(MigrationBuilder migrationBuilder)
	{
		migrationBuilder.Sql("""
		    ALTER TABLE classifications DROP COLUMN evidence_current;
		    ALTER TABLE games DROP COLUMN description_provenance;
		    ALTER TABLE games DROP COLUMN description_observed_at_utc;
		    ALTER TABLE games DROP COLUMN description;
		    """);
	}
}
