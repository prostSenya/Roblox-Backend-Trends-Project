using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Roblox.Trends.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ContentClassificationReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "evidence_json",
                table: "classifications",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "review_note",
                table: "classifications",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "reviewed_at_utc",
                table: "classifications",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "reviewed_by",
                table: "classifications",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "classifications",
                type: "text",
                nullable: false,
                defaultValue: "accepted");

            migrationBuilder.CreateIndex(
                name: "IX_classifications_status_target_kind_target_id_id",
                table: "classifications",
                columns: new[] { "status", "target_kind", "target_id", "id" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_classifications_status",
                table: "classifications",
                sql: "status IN ('suggested', 'accepted', 'rejected')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_classifications_status_target_kind_target_id_id",
                table: "classifications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_classifications_status",
                table: "classifications");

            migrationBuilder.DropColumn(
                name: "evidence_json",
                table: "classifications");

            migrationBuilder.DropColumn(
                name: "review_note",
                table: "classifications");

            migrationBuilder.DropColumn(
                name: "reviewed_at_utc",
                table: "classifications");

            migrationBuilder.DropColumn(
                name: "reviewed_by",
                table: "classifications");

            migrationBuilder.DropColumn(
                name: "status",
                table: "classifications");
        }
    }
}
