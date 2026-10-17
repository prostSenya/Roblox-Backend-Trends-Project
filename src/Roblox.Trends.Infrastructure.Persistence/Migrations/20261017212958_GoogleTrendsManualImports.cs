using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GoogleTrendsManualImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "search_imports",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    context_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    raw_csv_sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    raw_csv = table.Column<string>(type: "text", nullable: false),
                    content_json = table.Column<string>(type: "jsonb", nullable: false),
                    series_count = table.Column<int>(type: "integer", nullable: false),
                    point_count = table.Column<int>(type: "integer", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_search_imports", x => x.id);
                    table.CheckConstraint("ck_search_imports_bounds", "series_count BETWEEN 1 AND 8 AND point_count BETWEEN 1 AND 360 AND octet_length(raw_csv) <= 65536");
                    table.CheckConstraint("ck_search_imports_hashes", "payload_hash ~ '^[A-Fa-f0-9]{64}$' AND context_hash ~ '^[A-Fa-f0-9]{64}$' AND raw_csv_sha256 ~ '^[A-Fa-f0-9]{64}$'");
                    table.CheckConstraint("ck_search_imports_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateIndex(
                name: "IX_search_imports_expires_at_utc",
                table: "search_imports",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_search_imports_persisted_at_utc_id",
                table: "search_imports",
                columns: new[] { "persisted_at_utc", "id" });

            migrationBuilder.Sql("""
                CREATE FUNCTION reject_search_import_update() RETURNS trigger LANGUAGE plpgsql AS $immutable$
                BEGIN
                    RAISE EXCEPTION 'Search imports are immutable' USING ERRCODE = '23514';
                END;
                $immutable$;
                CREATE TRIGGER search_imports_immutable BEFORE UPDATE ON search_imports
                    FOR EACH ROW EXECUTE FUNCTION reject_search_import_update();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "search_imports");
            migrationBuilder.Sql("DROP FUNCTION reject_search_import_update();");
        }
    }
}
