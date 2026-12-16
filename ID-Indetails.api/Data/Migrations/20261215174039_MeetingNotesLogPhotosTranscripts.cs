using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MeetingNotesLogPhotosTranscripts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "voice_transcribed_at",
                table: "site_logs",
                type: "datetime(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "voice_transcript",
                table: "site_logs",
                type: "text",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "notes",
                table: "project_meetings",
                type: "text",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "notes_updated_at",
                table: "project_meetings",
                type: "datetime(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "notes_updated_by_id",
                table: "project_meetings",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "voice_transcripts",
                table: "company_settings",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "site_log_photos",
                columns: table => new
                {
                    site_log_id = table.Column<long>(type: "bigint", nullable: false),
                    file_id = table.Column<long>(type: "bigint", nullable: false),
                    position = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_site_log_photos", x => new { x.site_log_id, x.file_id });
                    table.ForeignKey(
                        name: "fk_site_log_photos_files_file_id",
                        column: x => x.file_id,
                        principalTable: "files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_site_log_photos_site_logs_site_log_id",
                        column: x => x.site_log_id,
                        principalTable: "site_logs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_project_meetings_notes_updated_by_id",
                table: "project_meetings",
                column: "notes_updated_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_site_log_photos_file_id",
                table: "site_log_photos",
                column: "file_id");

            migrationBuilder.AddForeignKey(
                name: "fk_project_meetings_users_notes_updated_by_id",
                table: "project_meetings",
                column: "notes_updated_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_project_meetings_users_notes_updated_by_id",
                table: "project_meetings");

            migrationBuilder.DropTable(
                name: "site_log_photos");

            migrationBuilder.DropIndex(
                name: "ix_project_meetings_notes_updated_by_id",
                table: "project_meetings");

            migrationBuilder.DropColumn(
                name: "voice_transcribed_at",
                table: "site_logs");

            migrationBuilder.DropColumn(
                name: "voice_transcript",
                table: "site_logs");

            migrationBuilder.DropColumn(
                name: "notes",
                table: "project_meetings");

            migrationBuilder.DropColumn(
                name: "notes_updated_at",
                table: "project_meetings");

            migrationBuilder.DropColumn(
                name: "notes_updated_by_id",
                table: "project_meetings");

            migrationBuilder.DropColumn(
                name: "voice_transcripts",
                table: "company_settings");
        }
    }
}
