using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MetadataClassificationCompleteness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "creator_id",
                table: "games",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "creator_type",
                table: "games",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "game_url",
                table: "games",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "icon_observed_at_utc",
                table: "games",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "icon_provenance",
                table: "games",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "icon_url",
                table: "games",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "metadata_observed_at_utc",
                table: "games",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "metadata_provenance",
                table: "games",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "metadata_quality",
                table: "games",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "updated_at_utc",
                table: "games",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "content_metadata_observed_at_utc",
                table: "external_entities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "content_metadata_provenance",
                table: "external_entities",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "description",
                table: "external_entities",
                type: "character varying(5000)",
                maxLength: 5000,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "duration_seconds",
                table: "external_entities",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "metadata_quality",
                table: "external_entities",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string[]>(
                name: "tags",
                table: "external_entities",
                type: "text[]",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_games_official_metadata",
                table: "games",
                sql: "(metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))\r\nAND ((creator_id IS NULL AND creator_type IS NULL) OR (creator_id IS NOT NULL AND creator_type IS NOT NULL AND creator_id > 0 AND creator_type IN ('User','Group')))\r\nAND (game_url IS NULL OR (root_place_id IS NOT NULL AND game_url='https://www.roblox.com/games/'||root_place_id::text))\r\nAND ((icon_url IS NULL AND icon_observed_at_utc IS NULL AND icon_provenance IS NULL)\r\n OR (icon_url IS NOT NULL AND icon_observed_at_utc IS NOT NULL AND icon_provenance IS NOT NULL))");

            migrationBuilder.AddCheckConstraint(
                name: "ck_external_content_metadata",
                table: "external_entities",
                sql: "(metadata_quality IS NULL OR metadata_quality IN ('observed','manual'))\r\nAND (duration_seconds IS NULL OR duration_seconds >= 0)\r\nAND (tags IS NULL OR cardinality(tags) <= 250 AND octet_length(array_to_string(tags,',')) <= 2000)\r\nAND ((content_metadata_observed_at_utc IS NULL AND content_metadata_provenance IS NULL\r\n  AND description IS NULL AND tags IS NULL AND duration_seconds IS NULL)\r\n OR (content_metadata_observed_at_utc IS NOT NULL AND content_metadata_provenance IS NOT NULL))");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_games_official_metadata",
                table: "games");

            migrationBuilder.DropCheckConstraint(
                name: "ck_external_content_metadata",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "creator_id",
                table: "games");

            migrationBuilder.DropColumn(
                name: "creator_type",
                table: "games");

            migrationBuilder.DropColumn(
                name: "game_url",
                table: "games");

            migrationBuilder.DropColumn(
                name: "icon_observed_at_utc",
                table: "games");

            migrationBuilder.DropColumn(
                name: "icon_provenance",
                table: "games");

            migrationBuilder.DropColumn(
                name: "icon_url",
                table: "games");

            migrationBuilder.DropColumn(
                name: "metadata_observed_at_utc",
                table: "games");

            migrationBuilder.DropColumn(
                name: "metadata_provenance",
                table: "games");

            migrationBuilder.DropColumn(
                name: "metadata_quality",
                table: "games");

            migrationBuilder.DropColumn(
                name: "updated_at_utc",
                table: "games");

            migrationBuilder.DropColumn(
                name: "content_metadata_observed_at_utc",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "content_metadata_provenance",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "description",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "duration_seconds",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "metadata_quality",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "tags",
                table: "external_entities");
        }
    }
}
