using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExternalContentMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "channel_id",
                table: "external_entities",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "metadata_observed_at_utc",
                table: "external_entities",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "metadata_provenance",
                table: "external_entities",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "published_at_utc",
                table: "external_entities",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "channel_id",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "metadata_observed_at_utc",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "metadata_provenance",
                table: "external_entities");

            migrationBuilder.DropColumn(
                name: "published_at_utc",
                table: "external_entities");
        }
    }
}
