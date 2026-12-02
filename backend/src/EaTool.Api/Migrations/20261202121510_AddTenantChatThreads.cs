using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantChatThreads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ModelChatThreads",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "ModelChatThreads",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Existing threads are workspace threads: take the tenant from their workspace.
            migrationBuilder.Sql(
                """
                UPDATE "ModelChatThreads" AS t
                SET "TenantId" = p."TenantId"
                FROM "Projects" AS p
                WHERE p."Id" = t."ProjectId";
                """);

            migrationBuilder.AddColumn<string>(
                name: "CardsJson",
                table: "ModelChatMessages",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelChatThreads_Tenant_User_Updated",
                table: "ModelChatThreads",
                columns: new[] { "TenantId", "UserId", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Tenant-wide threads (no workspace) cannot exist in the old schema.
            migrationBuilder.Sql(
                """
                DELETE FROM "ModelChatMessages" WHERE "ThreadId" IN (SELECT "Id" FROM "ModelChatThreads" WHERE "ProjectId" IS NULL);
                DELETE FROM "ModelChatThreads" WHERE "ProjectId" IS NULL;
                """);

            migrationBuilder.DropIndex(
                name: "IX_ModelChatThreads_Tenant_User_Updated",
                table: "ModelChatThreads");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "ModelChatThreads");

            migrationBuilder.DropColumn(
                name: "CardsJson",
                table: "ModelChatMessages");

            migrationBuilder.AlterColumn<Guid>(
                name: "ProjectId",
                table: "ModelChatThreads",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
