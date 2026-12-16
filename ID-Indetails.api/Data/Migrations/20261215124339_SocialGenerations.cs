using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SocialGenerations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_social_assets_source",
                table: "social_assets");

            migrationBuilder.AddColumn<bool>(
                name: "ai_label",
                table: "social_posts",
                type: "tinyint(1)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ai_label_set_at",
                table: "social_posts",
                type: "datetime(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ai_label_set_by_id",
                table: "social_posts",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "social_generations",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    submit_key = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    source_asset_id = table.Column<long>(type: "bigint", nullable: false),
                    second_asset_id = table.Column<long>(type: "bigint", nullable: true),
                    preset = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    duration_seconds = table.Column<int>(type: "int", nullable: true),
                    note = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    endpoint_id = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    external_request_id = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    estimate_usd = table.Column<decimal>(type: "decimal(12,6)", precision: 12, scale: 6, nullable: false),
                    cost_usd = table.Column<decimal>(type: "decimal(12,6)", precision: 12, scale: 6, nullable: false),
                    result_asset_id = table.Column<long>(type: "bigint", nullable: true),
                    error = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    requested_by_id = table.Column<long>(type: "bigint", nullable: false),
                    by_proton = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false),
                    submitted_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true),
                    finished_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_social_generations", x => x.id);
                    table.CheckConstraint("ck_social_generations_duration", "`duration_seconds` IS NULL OR `duration_seconds` > 0");
                    table.CheckConstraint("ck_social_generations_kind", "`kind` IN ('animate', 'transition', 'relight', 'stage')");
                    table.CheckConstraint("ck_social_generations_money", "`estimate_usd` >= 0 AND `cost_usd` >= 0");
                    table.CheckConstraint("ck_social_generations_status", "`status` IN ('queued', 'running', 'done', 'failed', 'refused')");
                    table.ForeignKey(
                        name: "fk_social_generations_social_assets_result_asset_id",
                        column: x => x.result_asset_id,
                        principalTable: "social_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_social_generations_social_assets_second_asset_id",
                        column: x => x.second_asset_id,
                        principalTable: "social_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_social_generations_social_assets_source_asset_id",
                        column: x => x.source_asset_id,
                        principalTable: "social_assets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_social_generations_users_requested_by_id",
                        column: x => x.requested_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ix_social_posts_ai_label_set_by_id",
                table: "social_posts",
                column: "ai_label_set_by_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_social_assets_source",
                table: "social_assets",
                sql: "`source` IN ('upload', 'website', 'project', 'generated')");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_created_at",
                table: "social_generations",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_requested_by_id",
                table: "social_generations",
                column: "requested_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_result_asset_id",
                table: "social_generations",
                column: "result_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_second_asset_id",
                table: "social_generations",
                column: "second_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_source_asset_id",
                table: "social_generations",
                column: "source_asset_id");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_status_id",
                table: "social_generations",
                columns: new[] { "status", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_submit_key",
                table: "social_generations",
                column: "submit_key",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_social_posts_users_ai_label_set_by_id",
                table: "social_posts",
                column: "ai_label_set_by_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_social_posts_users_ai_label_set_by_id",
                table: "social_posts");

            migrationBuilder.DropTable(
                name: "social_generations");

            migrationBuilder.DropIndex(
                name: "ix_social_posts_ai_label_set_by_id",
                table: "social_posts");

            migrationBuilder.DropCheckConstraint(
                name: "ck_social_assets_source",
                table: "social_assets");

            migrationBuilder.DropColumn(
                name: "ai_label",
                table: "social_posts");

            migrationBuilder.DropColumn(
                name: "ai_label_set_at",
                table: "social_posts");

            migrationBuilder.DropColumn(
                name: "ai_label_set_by_id",
                table: "social_posts");

            // the narrower check would refuse them: an item Higgsfield made stays, as one that was uploaded
            migrationBuilder.Sql("UPDATE `social_assets` SET `source` = 'upload', `source_ref` = NULL WHERE `source` = 'generated';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_social_assets_source",
                table: "social_assets",
                sql: "`source` IN ('upload', 'website', 'project')");
        }
    }
}
