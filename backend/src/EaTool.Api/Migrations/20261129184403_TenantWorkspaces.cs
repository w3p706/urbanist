using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class TenantWorkspaces : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_Teams_TeamId",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectTeamShares_Projects_ProjectId",
                table: "ProjectTeamShares");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectTeamShares_Teams_TeamId",
                table: "ProjectTeamShares");

            migrationBuilder.DropIndex(
                name: "IX_Teams_Name",
                table: "Teams");

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "Teams",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "ProjectTeamShares",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "Projects",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "PersonalAccessTokens",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Teams_TenantId_Id",
                table: "Teams",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Projects_TenantId_Id",
                table: "Projects",
                columns: new[] { "TenantId", "Id" });

            migrationBuilder.CreateTable(
                name: "Tenants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tenants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TenantMemberships",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsTenantAdmin = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TenantMemberships", x => new { x.TenantId, x.UserId });
                    table.ForeignKey(
                        name: "FK_TenantMemberships_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TenantMemberships_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                INSERT INTO "Tenants" ("Id", "Name")
                SELECT '2dd11f47-7b97-43bc-91cc-a85b863ffc79', 'Standard-Mandant'
                WHERE EXISTS (SELECT 1 FROM "Teams") OR EXISTS (SELECT 1 FROM "PersonalAccessTokens");

                UPDATE "Teams" SET "TenantId" = '2dd11f47-7b97-43bc-91cc-a85b863ffc79';
                UPDATE "Projects" p SET "TenantId" = t."TenantId" FROM "Teams" t WHERE t."Id" = p."TeamId";
                UPDATE "ProjectTeamShares" s SET "TenantId" = p."TenantId" FROM "Projects" p WHERE p."Id" = s."ProjectId";
                UPDATE "PersonalAccessTokens" SET "TenantId" = '2dd11f47-7b97-43bc-91cc-a85b863ffc79';

                INSERT INTO "TenantMemberships" ("TenantId", "UserId", "IsTenantAdmin")
                SELECT DISTINCT t."TenantId", m."UserId", FALSE FROM "TeamMembers" m
                JOIN "Teams" t ON t."Id" = m."TeamId";
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Teams_TenantId_Name",
                table: "Teams",
                columns: new[] { "TenantId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTeamShares_TenantId_ProjectId",
                table: "ProjectTeamShares",
                columns: new[] { "TenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProjectTeamShares_TenantId_TeamId",
                table: "ProjectTeamShares",
                columns: new[] { "TenantId", "TeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_TenantId_TeamId",
                table: "Projects",
                columns: new[] { "TenantId", "TeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_TenantMemberships_UserId",
                table: "TenantMemberships",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_Teams_TenantId_TeamId",
                table: "Projects",
                columns: new[] { "TenantId", "TeamId" },
                principalTable: "Teams",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectTeamShares_Projects_TenantId_ProjectId",
                table: "ProjectTeamShares",
                columns: new[] { "TenantId", "ProjectId" },
                principalTable: "Projects",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectTeamShares_Teams_TenantId_TeamId",
                table: "ProjectTeamShares",
                columns: new[] { "TenantId", "TeamId" },
                principalTable: "Teams",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Teams_Tenants_TenantId",
                table: "Teams",
                column: "TenantId",
                principalTable: "Tenants",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_Teams_TenantId_TeamId",
                table: "Projects");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectTeamShares_Projects_TenantId_ProjectId",
                table: "ProjectTeamShares");

            migrationBuilder.DropForeignKey(
                name: "FK_ProjectTeamShares_Teams_TenantId_TeamId",
                table: "ProjectTeamShares");

            migrationBuilder.DropForeignKey(
                name: "FK_Teams_Tenants_TenantId",
                table: "Teams");

            migrationBuilder.DropTable(
                name: "TenantMemberships");

            migrationBuilder.DropTable(
                name: "Tenants");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Teams_TenantId_Id",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_Teams_TenantId_Name",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTeamShares_TenantId_ProjectId",
                table: "ProjectTeamShares");

            migrationBuilder.DropIndex(
                name: "IX_ProjectTeamShares_TenantId_TeamId",
                table: "ProjectTeamShares");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Projects_TenantId_Id",
                table: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Projects_TenantId_TeamId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "ProjectTeamShares");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "PersonalAccessTokens");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_Name",
                table: "Teams",
                column: "Name",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_Teams_TeamId",
                table: "Projects",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectTeamShares_Projects_ProjectId",
                table: "ProjectTeamShares",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ProjectTeamShares_Teams_TeamId",
                table: "ProjectTeamShares",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
