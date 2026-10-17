using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "analysis_snapshots",
                columns: table => new
                {
                    snapshot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    algorithm_version = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    period_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    period_end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    games_json = table.Column<string>(type: "jsonb", nullable: false),
                    inputs_json = table.Column<string>(type: "jsonb", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_analysis_snapshots", x => x.snapshot_id);
                    table.CheckConstraint("ck_analysis_snapshots_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateTable(
                name: "classifications",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<string>(type: "text", nullable: false),
                    label_type = table.Column<string>(type: "text", nullable: false),
                    label_value = table.Column<string>(type: "text", nullable: false),
                    confidence = table.Column<string>(type: "text", nullable: false),
                    source = table.Column<string>(type: "text", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classifications", x => x.id);
                    table.CheckConstraint("ck_classifications_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateTable(
                name: "external_entities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_id = table.Column<string>(type: "text", nullable: false),
                    external_entity_id = table.Column<string>(type: "text", nullable: false),
                    entity_kind = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    url = table.Column<string>(type: "text", nullable: true),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_entities", x => x.id);
                    table.CheckConstraint("ck_external_entities_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateTable(
                name: "external_observations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_id = table.Column<Guid>(type: "uuid", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    semantic_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_id = table.Column<string>(type: "text", nullable: false),
                    external_entity_id = table.Column<string>(type: "text", nullable: false),
                    entity_kind = table.Column<string>(type: "text", nullable: false),
                    metric_key = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<decimal>(type: "numeric", nullable: false),
                    unit_scale = table.Column<string>(type: "text", nullable: false),
                    window_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    window_end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    observed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    collected_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    region = table.Column<string>(type: "text", nullable: true),
                    language = table.Column<string>(type: "text", nullable: true),
                    data_quality = table.Column<string>(type: "text", nullable: false),
                    provenance = table.Column<string>(type: "text", nullable: false),
                    adapter_version = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_observations", x => x.id);
                    table.CheckConstraint("ck_external_observations_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.CheckConstraint("ck_external_observations_window", "window_start_utc <= window_end_utc");
                });

            migrationBuilder.CreateTable(
                name: "game_observations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    universe_id = table.Column<long>(type: "bigint", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    semantic_key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payload_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_id = table.Column<string>(type: "text", nullable: false),
                    external_entity_id = table.Column<string>(type: "text", nullable: false),
                    entity_kind = table.Column<string>(type: "text", nullable: false),
                    metric_key = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<decimal>(type: "numeric", nullable: false),
                    unit_scale = table.Column<string>(type: "text", nullable: false),
                    window_start_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    window_end_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    observed_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    collected_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    region = table.Column<string>(type: "text", nullable: true),
                    language = table.Column<string>(type: "text", nullable: true),
                    data_quality = table.Column<string>(type: "text", nullable: false),
                    provenance = table.Column<string>(type: "text", nullable: false),
                    adapter_version = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_game_observations", x => x.id);
                    table.CheckConstraint("ck_game_observations_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.CheckConstraint("ck_game_observations_window", "window_start_utc <= window_end_utc");
                });

            migrationBuilder.CreateTable(
                name: "games",
                columns: table => new
                {
                    universe_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    root_place_id = table.Column<long>(type: "bigint", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    developer_name = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    first_seen_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_games", x => x.universe_id);
                    table.CheckConstraint("ck_games_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateTable(
                name: "jobs",
                columns: table => new
                {
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    job_type = table.Column<string>(type: "text", nullable: false),
                    source_id = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    priority = table.Column<int>(type: "integer", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    max_attempts = table.Column<int>(type: "integer", nullable: false),
                    available_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    finished_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    lease_owner = table.Column<string>(type: "text", nullable: true),
                    lease_token = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    checkpoint_json = table.Column<string>(type: "jsonb", nullable: true),
                    result_id = table.Column<Guid>(type: "uuid", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_jobs", x => x.job_id);
                    table.CheckConstraint("ck_jobs_attempts", "max_attempts BETWEEN 1 AND 100 AND attempt_count BETWEEN 0 AND max_attempts");
                    table.CheckConstraint("ck_jobs_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.CheckConstraint("ck_jobs_status", "status IN ('queued', 'running', 'completed', 'failed')");
                });

            migrationBuilder.CreateTable(
                name: "notes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    target_kind = table.Column<string>(type: "text", nullable: false),
                    target_id = table.Column<string>(type: "text", nullable: false),
                    author = table.Column<string>(type: "text", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notes", x => x.id);
                    table.CheckConstraint("ck_notes_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                });

            migrationBuilder.CreateTable(
                name: "snapshot_rows",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    snapshot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_kind = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<string>(type: "text", nullable: false),
                    popularity_score = table.Column<decimal>(type: "numeric", nullable: true),
                    growth_score = table.Column<decimal>(type: "numeric", nullable: true),
                    opportunity_score = table.Column<decimal>(type: "numeric", nullable: true),
                    phase = table.Column<string>(type: "text", nullable: false),
                    confidence = table.Column<string>(type: "text", nullable: false),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_snapshot_rows", x => x.id);
                    table.CheckConstraint("ck_snapshot_rows_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.ForeignKey(
                        name: "FK_snapshot_rows_analysis_snapshots_snapshot_id",
                        column: x => x.snapshot_id,
                        principalTable: "analysis_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "export_jobs",
                columns: table => new
                {
                    job_id = table.Column<Guid>(type: "uuid", nullable: false),
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    file_url = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    persisted_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_export_jobs", x => x.job_id);
                    table.CheckConstraint("ck_export_jobs_retention", "expires_at_utc > persisted_at_utc AND expires_at_utc <= persisted_at_utc + INTERVAL '1080 hours'");
                    table.ForeignKey(
                        name: "FK_export_jobs_jobs_job_id",
                        column: x => x.job_id,
                        principalTable: "jobs",
                        principalColumn: "job_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_analysis_snapshots_expires_at_utc",
                table: "analysis_snapshots",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_classifications_expires_at_utc",
                table: "classifications",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_classifications_target_kind_target_id_label_type_id",
                table: "classifications",
                columns: new[] { "target_kind", "target_id", "label_type", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_export_jobs_expires_at_utc",
                table: "export_jobs",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_external_entities_expires_at_utc",
                table: "external_entities",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_external_entities_source_id_entity_kind_external_entity_id",
                table: "external_entities",
                columns: new[] { "source_id", "entity_kind", "external_entity_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_observations_entity_id_metric_key_observed_at_utc_~",
                table: "external_observations",
                columns: new[] { "entity_id", "metric_key", "observed_at_utc", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_external_observations_expires_at_utc",
                table: "external_observations",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_external_observations_semantic_key",
                table: "external_observations",
                column: "semantic_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_game_observations_expires_at_utc",
                table: "game_observations",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_game_observations_semantic_key",
                table: "game_observations",
                column: "semantic_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_game_observations_universe_id_metric_key_observed_at_utc_id",
                table: "game_observations",
                columns: new[] { "universe_id", "metric_key", "observed_at_utc", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_games_expires_at_utc",
                table: "games",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_games_name_universe_id",
                table: "games",
                columns: new[] { "name", "universe_id" });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_expires_at_utc",
                table: "jobs",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_jobs_job_type_source_id_status_available_at_utc_priority_jo~",
                table: "jobs",
                columns: new[] { "job_type", "source_id", "status", "available_at_utc", "priority", "job_id" });

            migrationBuilder.CreateIndex(
                name: "IX_jobs_status_lease_until_utc",
                table: "jobs",
                columns: new[] { "status", "lease_until_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_notes_expires_at_utc",
                table: "notes",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_notes_target_kind_target_id_created_at_utc_id",
                table: "notes",
                columns: new[] { "target_kind", "target_id", "created_at_utc", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_snapshot_rows_expires_at_utc",
                table: "snapshot_rows",
                column: "expires_at_utc");

            migrationBuilder.CreateIndex(
                name: "IX_snapshot_rows_snapshot_id",
                table: "snapshot_rows",
                column: "snapshot_id");

            migrationBuilder.Sql("""
                CREATE FUNCTION enforce_owned_retention() RETURNS trigger LANGUAGE plpgsql AS $owned$
                DECLARE parent_expiry timestamptz;
                BEGIN
                    IF TG_TABLE_NAME = 'snapshot_rows' THEN
                        SELECT expires_at_utc INTO parent_expiry FROM analysis_snapshots WHERE snapshot_id = NEW.snapshot_id;
                    ELSE
                        SELECT expires_at_utc INTO parent_expiry FROM jobs WHERE job_id = NEW.job_id;
                    END IF;
                    IF parent_expiry IS NOT NULL AND NEW.expires_at_utc > parent_expiry THEN
                        RAISE EXCEPTION 'Owned row cannot outlive its parent' USING ERRCODE = '23514';
                    END IF;
                    RETURN NEW;
                END;
                $owned$;
                CREATE TRIGGER snapshot_rows_retention BEFORE INSERT OR UPDATE ON snapshot_rows
                    FOR EACH ROW EXECUTE FUNCTION enforce_owned_retention();
                CREATE TRIGGER export_jobs_retention BEFORE INSERT OR UPDATE ON export_jobs
                    FOR EACH ROW EXECUTE FUNCTION enforce_owned_retention();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "classifications");

            migrationBuilder.DropTable(
                name: "export_jobs");

            migrationBuilder.DropTable(
                name: "external_entities");

            migrationBuilder.DropTable(
                name: "external_observations");

            migrationBuilder.DropTable(
                name: "game_observations");

            migrationBuilder.DropTable(
                name: "games");

            migrationBuilder.DropTable(
                name: "notes");

            migrationBuilder.DropTable(
                name: "snapshot_rows");

            migrationBuilder.DropTable(
                name: "jobs");

            migrationBuilder.DropTable(
                name: "analysis_snapshots");

            migrationBuilder.Sql("DROP FUNCTION enforce_owned_retention();");
        }
    }
}
