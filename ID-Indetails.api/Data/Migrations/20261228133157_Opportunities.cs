using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ID_Indetails.api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Opportunities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "opportunities",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    name = table.Column<string>(type: "varchar(160)", maxLength: 160, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    organisation = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    service = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    market = table.Column<string>(type: "char(2)", fixedLength: true, maxLength: 2, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    city = table.Column<string>(type: "varchar(80)", maxLength: 80, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    source = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    introduced_by = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    lead_id = table.Column<long>(type: "bigint", nullable: true),
                    website_enquiry_id = table.Column<long>(type: "bigint", nullable: true),
                    social_lead_id = table.Column<long>(type: "bigint", nullable: true),
                    client_id = table.Column<long>(type: "bigint", nullable: true),
                    stage = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    stage_since = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false),
                    owner_id = table.Column<long>(type: "bigint", nullable: false),
                    next_step = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    next_step_on = table.Column<DateOnly>(type: "date", nullable: true),
                    lost_reason = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_name = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_role = table.Column<string>(type: "varchar(120)", maxLength: 120, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_email = table.Column<string>(type: "varchar(254)", maxLength: 254, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    contact_phone = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    closed_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: true),
                    created_by_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false),
                    updated_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opportunities", x => x.id);
                    table.CheckConstraint("ck_opportunities_closed_with_date", "(`stage` IN ('won', 'lost')) = (`closed_at` IS NOT NULL)");
                    table.CheckConstraint("ck_opportunities_date_with_step", "`next_step_on` IS NULL OR `next_step` IS NOT NULL");
                    table.CheckConstraint("ck_opportunities_lost_reason", "`lost_reason` IN ('architect_appointed', 'price', 'no_reply', 'not_a_fit', 'cancelled', 'other')");
                    table.CheckConstraint("ck_opportunities_lost_with_reason", "(`stage` = 'lost') = (`lost_reason` IS NOT NULL)");
                    table.CheckConstraint("ck_opportunities_service", "`service` IN ('architecture', 'interior', 'landscape', 'construction', 'supervision', 'renovation', 'consultancy', 'other')");
                    table.CheckConstraint("ck_opportunities_source", "`source` IN ('lead_search', 'enquiry', 'lead_ad', 'referral', 'past_client', 'partner', 'event', 'other')");
                    table.CheckConstraint("ck_opportunities_stage", "`stage` IN ('research', 'contacted', 'meeting', 'proposal', 'won', 'lost')");
                    table.ForeignKey(
                        name: "fk_opportunities_clients_client_id",
                        column: x => x.client_id,
                        principalTable: "clients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_opportunities_leads_lead_id",
                        column: x => x.lead_id,
                        principalTable: "leads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_opportunities_social_leads_social_lead_id",
                        column: x => x.social_lead_id,
                        principalTable: "social_leads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_opportunities_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opportunities_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_opportunities_website_enquiries_website_enquiry_id",
                        column: x => x.website_enquiry_id,
                        principalTable: "website_enquiries",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "opportunity_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    opportunity_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    from_stage = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    to_stage = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    text = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    by_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTime>(type: "datetime(3)", precision: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_opportunity_events", x => x.id);
                    table.CheckConstraint("ck_opportunity_events_from_stage", "`from_stage` IN ('research', 'contacted', 'meeting', 'proposal', 'won', 'lost')");
                    table.CheckConstraint("ck_opportunity_events_kind", "`kind` IN ('created', 'moved', 'owner', 'next_step', 'contact_made', 'note')");
                    table.CheckConstraint("ck_opportunity_events_to_stage", "`to_stage` IN ('research', 'contacted', 'meeting', 'proposal', 'won', 'lost')");
                    table.ForeignKey(
                        name: "fk_opportunity_events_opportunities_opportunity_id",
                        column: x => x.opportunity_id,
                        principalTable: "opportunities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_opportunity_events_users_by_id",
                        column: x => x.by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "permissions",
                columns: new[] { "code", "description", "domain_code" },
                values: new object[,]
                {
                    { "opportunity:manage", "Add, change, move, win, lose and delete opportunities", "leads" },
                    { "opportunity:view", "See the opportunity board: the work the company is trying to win, its contacts and history", "leads" }
                });

            migrationBuilder.InsertData(
                table: "role_permissions",
                columns: new[] { "permission_code", "role_code" },
                values: new object[,]
                {
                    { "opportunity:manage", "super_admin" },
                    { "opportunity:view", "super_admin" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_client_id",
                table: "opportunities",
                column: "client_id");

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_created_by_id",
                table: "opportunities",
                column: "created_by_id");

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_lead_id",
                table: "opportunities",
                column: "lead_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_owner_id_stage",
                table: "opportunities",
                columns: new[] { "owner_id", "stage" });

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_social_lead_id",
                table: "opportunities",
                column: "social_lead_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_stage_next_step_on",
                table: "opportunities",
                columns: new[] { "stage", "next_step_on" });

            migrationBuilder.CreateIndex(
                name: "ix_opportunities_website_enquiry_id",
                table: "opportunities",
                column: "website_enquiry_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_opportunity_events_by_id",
                table: "opportunity_events",
                column: "by_id");

            migrationBuilder.CreateIndex(
                name: "ix_opportunity_events_opportunity_id_created_at",
                table: "opportunity_events",
                columns: new[] { "opportunity_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_opportunity_events_to_stage_created_at",
                table: "opportunity_events",
                columns: new[] { "to_stage", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // grants of these permissions to people, made since, would keep the permissions from being deleted
            migrationBuilder.Sql("DELETE FROM `user_permission_overrides` WHERE `permission_code` IN ('opportunity:view', 'opportunity:manage');");

            migrationBuilder.DropTable(
                name: "opportunity_events");

            migrationBuilder.DropTable(
                name: "opportunities");

            migrationBuilder.DeleteData(
                table: "role_permissions",
                keyColumns: new[] { "permission_code", "role_code" },
                keyValues: new object[] { "opportunity:manage", "super_admin" });

            migrationBuilder.DeleteData(
                table: "role_permissions",
                keyColumns: new[] { "permission_code", "role_code" },
                keyValues: new object[] { "opportunity:view", "super_admin" });

            migrationBuilder.DeleteData(
                table: "permissions",
                keyColumn: "code",
                keyValue: "opportunity:manage");

            migrationBuilder.DeleteData(
                table: "permissions",
                keyColumn: "code",
                keyValue: "opportunity:view");
        }
    }
}
