using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProtonFollowUps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_proton_actions_status",
                table: "proton_actions");

            migrationBuilder.AddColumn<DateTime>(
                name: "run_at",
                table: "proton_actions",
                type: "datetime(3)",
                precision: 3,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "proton_commitments",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    text = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    due_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true),
                    project_id = table.Column<long>(type: "bigint", nullable: true),
                    client_id = table.Column<long>(type: "bigint", nullable: true),
                    person_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false),
                    closed_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true),
                    last_raised_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proton_commitments", x => x.id);
                    table.CheckConstraint("ck_proton_commitments_kind", "`kind` IN ('promise', 'waiting_on', 'reminder')");
                    table.CheckConstraint("ck_proton_commitments_status", "`status` IN ('open', 'done', 'dropped')");
                    table.ForeignKey(
                        name: "fk_proton_commitments_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_proton_commitments_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_proton_commitments_users_person_id",
                        column: x => x.person_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proton_commitments_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_proton_actions_status",
                table: "proton_actions",
                sql: "`status` IN ('pending', 'scheduled', 'executing', 'succeeded', 'failed', 'cancelled', 'superseded', 'expired')");

            migrationBuilder.CreateIndex(
                name: "ix_proton_commitments_client_id",
                table: "proton_commitments",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_proton_commitments_person_id",
                table: "proton_commitments",
                column: "person_id");

            migrationBuilder.CreateIndex(
                name: "ix_proton_commitments_project_id",
                table: "proton_commitments",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "ix_proton_commitments_status_due_at",
                table: "proton_commitments",
                columns: new[] { "status", "due_at" });

            migrationBuilder.CreateIndex(
                name: "ix_proton_commitments_user_id_status_due_at",
                table: "proton_commitments",
                columns: new[] { "user_id", "status", "due_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "proton_commitments");

            migrationBuilder.DropCheckConstraint(
                name: "ck_proton_actions_status",
                table: "proton_actions");

            migrationBuilder.DropColumn(
                name: "run_at",
                table: "proton_actions");

            // the old rule doesn't know "scheduled": a change still waiting for its time is cancelled, never left to break it
            migrationBuilder.Sql("UPDATE `proton_actions` SET `status` = 'cancelled' WHERE `status` = 'scheduled';");

            migrationBuilder.AddCheckConstraint(
                name: "ck_proton_actions_status",
                table: "proton_actions",
                sql: "`status` IN ('pending', 'executing', 'succeeded', 'failed', 'cancelled', 'superseded', 'expired')");
        }
    }
}
