using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ID_Indetails.api.Data.Migrations
{
    /// <summary>
    /// The memory file Proton keeps for a person (docs/proton.md, "The memory file"): the permission
    /// <c>proton_memory:use</c>, for super admins only, and on a saved chat's messages what Proton saved to or removed
    /// from the file with an answer, as it was shown. The files themselves are on the server's disk, not here.
    /// Additive: no existing row changes.
    /// </summary>
    public partial class ProtonMemoryFile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "memory",
                table: "proton_conversation_messages",
                type: "json",
                maxLength: 255,
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "permissions",
                columns: new[] { "code", "description", "domain_code" },
                values: new object[] { "proton_memory:use", "Have Proton keep a memory file about them: notes it takes from what they tell it, to use in later chats", null });

            migrationBuilder.InsertData(
                table: "role_permissions",
                columns: new[] { "permission_code", "role_code" },
                values: new object[] { "proton_memory:use", "super_admin" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // grants and revokes made to people go before the permission itself
            migrationBuilder.Sql("DELETE FROM `user_permission_overrides` WHERE `permission_code` = 'proton_memory:use';");

            migrationBuilder.DeleteData(
                table: "role_permissions",
                keyColumns: new[] { "permission_code", "role_code" },
                keyValues: new object[] { "proton_memory:use", "super_admin" });

            migrationBuilder.DeleteData(
                table: "permissions",
                keyColumn: "code",
                keyValue: "proton_memory:use");

            migrationBuilder.DropColumn(
                name: "memory",
                table: "proton_conversation_messages");
        }
    }
}
