using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class EnforceTenantMembership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers");

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "TeamMembers",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.Sql("""
                UPDATE "TeamMembers" m SET "TenantId" = t."TenantId"
                FROM "Teams" t WHERE t."Id" = m."TeamId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_TenantId_TeamId",
                table: "TeamMembers",
                columns: new[] { "TenantId", "TeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_TenantId_UserId",
                table: "TeamMembers",
                columns: new[] { "TenantId", "UserId" });

            migrationBuilder.CreateIndex(
                name: "IX_PersonalAccessTokens_TenantId",
                table: "PersonalAccessTokens",
                column: "TenantId");

            migrationBuilder.AddForeignKey(
                name: "FK_PersonalAccessTokens_Tenants_TenantId",
                table: "PersonalAccessTokens",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_Teams_TenantId_TeamId",
                table: "TeamMembers",
                columns: new[] { "TenantId", "TeamId" },
                principalTable: "Teams",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_TenantMemberships_TenantId_UserId",
                table: "TeamMembers",
                columns: new[] { "TenantId", "UserId" },
                principalTable: "TenantMemberships",
                principalColumns: new[] { "TenantId", "UserId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PersonalAccessTokens_Tenants_TenantId",
                table: "PersonalAccessTokens");

            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_Teams_TenantId_TeamId",
                table: "TeamMembers");

            migrationBuilder.DropForeignKey(
                name: "FK_TeamMembers_TenantMemberships_TenantId_UserId",
                table: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_TeamMembers_TenantId_TeamId",
                table: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_TeamMembers_TenantId_UserId",
                table: "TeamMembers");

            migrationBuilder.DropIndex(
                name: "IX_PersonalAccessTokens_TenantId",
                table: "PersonalAccessTokens");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "TeamMembers");

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMembers_Teams_TeamId",
                table: "TeamMembers",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
