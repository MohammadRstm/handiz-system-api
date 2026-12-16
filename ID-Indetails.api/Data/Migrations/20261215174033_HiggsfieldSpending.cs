using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <summary>
    /// Higgsfield's monthly cap set from the app (docs/social-media.md, "Spending and the cap"): the table
    /// <c>social_generation_caps</c>, rows added and never edited, empty until someone sets a cap (the configured
    /// <c>Social:Higgsfield:MonthlyCapUsd</c> applies until then), and the permission <c>higgsfield_budget:manage</c> for
    /// super admins. Additive: no existing row changes.
    /// </summary>
    public partial class HiggsfieldSpending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "social_generation_caps",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    amount_usd = table.Column<decimal>(type: "decimal(12,2)", precision: 12, scale: 2, nullable: false),
                    note = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    set_by_id = table.Column<long>(type: "bigint", nullable: false),
                    set_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_social_generation_caps", x => x.id);
                    table.CheckConstraint("ck_social_generation_caps_amount", "`amount_usd` >= 0");
                    table.ForeignKey(
                        name: "fk_social_generation_caps_users_set_by_id",
                        column: x => x.set_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "permissions",
                columns: new[] { "code", "description", "domain_code" },
                values: new object[] { "higgsfield_budget:manage", "See what Higgsfield spends making media for social posts, and set its monthly cap", null });

            migrationBuilder.InsertData(
                table: "role_permissions",
                columns: new[] { "permission_code", "role_code" },
                values: new object[] { "higgsfield_budget:manage", "super_admin" });

            migrationBuilder.CreateIndex(
                name: "ix_social_generation_caps_month_id",
                table: "social_generation_caps",
                columns: new[] { "month", "id" });

            migrationBuilder.CreateIndex(
                name: "ix_social_generation_caps_set_by_id",
                table: "social_generation_caps",
                column: "set_by_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "social_generation_caps");

            // grants and revokes made to people go before the permission itself
            migrationBuilder.Sql("DELETE FROM `user_permission_overrides` WHERE `permission_code` = 'higgsfield_budget:manage';");

            migrationBuilder.DeleteData(
                table: "role_permissions",
                keyColumns: new[] { "permission_code", "role_code" },
                keyValues: new object[] { "higgsfield_budget:manage", "super_admin" });

            migrationBuilder.DeleteData(
                table: "permissions",
                keyColumn: "code",
                keyValue: "higgsfield_budget:manage");
        }
    }
}
