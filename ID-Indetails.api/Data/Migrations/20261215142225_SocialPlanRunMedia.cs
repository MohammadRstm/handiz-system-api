using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SocialPlanRunMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "media_limit_usd",
                table: "social_plan_runs",
                type: "decimal(10,2)",
                precision: 10,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<long>(
                name: "plan_run_id",
                table: "social_generations",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_social_plan_runs_media_limit_non_negative",
                table: "social_plan_runs",
                sql: "`media_limit_usd` >= 0");

            migrationBuilder.CreateIndex(
                name: "ix_social_generations_plan_run_id",
                table: "social_generations",
                column: "plan_run_id");

            migrationBuilder.AddForeignKey(
                name: "fk_social_generations_social_plan_runs_plan_run_id",
                table: "social_generations",
                column: "plan_run_id",
                principalTable: "social_plan_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_social_generations_social_plan_runs_plan_run_id",
                table: "social_generations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_social_plan_runs_media_limit_non_negative",
                table: "social_plan_runs");

            migrationBuilder.DropIndex(
                name: "ix_social_generations_plan_run_id",
                table: "social_generations");

            migrationBuilder.DropColumn(
                name: "media_limit_usd",
                table: "social_plan_runs");

            migrationBuilder.DropColumn(
                name: "plan_run_id",
                table: "social_generations");
        }
    }
}
