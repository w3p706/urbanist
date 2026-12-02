using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddEntityOwnership : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OwnerUserId",
                table: "DiagramViews",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_OwnerUserId",
                table: "ModelElements",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_ProjectId_OwnerUserId",
                table: "ModelElements",
                columns: new[] { "ProjectId", "OwnerUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_DiagramViews_OwnerUserId",
                table: "DiagramViews",
                column: "OwnerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DiagramViews_ProjectId_OwnerUserId",
                table: "DiagramViews",
                columns: new[] { "ProjectId", "OwnerUserId" });

            migrationBuilder.AddForeignKey(
                name: "FK_DiagramViews_Users_OwnerUserId",
                table: "DiagramViews",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_Users_OwnerUserId",
                table: "ModelElements",
                column: "OwnerUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Backfill: resolve legacy free-text ApplicationAssessments.Owner values to a real AppUser
            // when they match (case-insensitive) the e-mail or display name of exactly one active
            // project member (owner team or shared team). Unresolved values stay in the legacy column.
            if (migrationBuilder.ActiveProvider == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                migrationBuilder.Sql("""
                    WITH members AS (
                        SELECT p."Id" AS "ProjectId", u."Id" AS "UserId", u."Email", u."DisplayName"
                        FROM "Projects" p
                        JOIN "TeamMembers" m ON m."TeamId" = p."TeamId"
                        JOIN "Users" u ON u."Id" = m."UserId"
                        WHERE u."IsActive"
                        UNION
                        SELECT s."ProjectId", u."Id", u."Email", u."DisplayName"
                        FROM "ProjectTeamShares" s
                        JOIN "TeamMembers" m ON m."TeamId" = s."TeamId"
                        JOIN "Users" u ON u."Id" = m."UserId"
                        WHERE u."IsActive"
                    ),
                    candidates AS (
                        SELECT DISTINCT a."ElementId", mem."UserId"
                        FROM "ApplicationAssessments" a
                        JOIN members mem
                          ON mem."ProjectId" = a."ProjectId"
                         AND (lower(mem."Email") = lower(btrim(a."Owner"))
                              OR lower(mem."DisplayName") = lower(btrim(a."Owner")))
                        WHERE btrim(a."Owner") <> ''
                    ),
                    unique_matches AS (
                        SELECT "ElementId", (min("UserId"::text))::uuid AS "UserId"
                        FROM candidates
                        GROUP BY "ElementId"
                        HAVING count(*) = 1
                    )
                    UPDATE "ModelElements" e
                    SET "OwnerUserId" = um."UserId"
                    FROM unique_matches um
                    WHERE e."Id" = um."ElementId" AND e."OwnerUserId" IS NULL;
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DiagramViews_Users_OwnerUserId",
                table: "DiagramViews");

            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_Users_OwnerUserId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_OwnerUserId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_ProjectId_OwnerUserId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_DiagramViews_OwnerUserId",
                table: "DiagramViews");

            migrationBuilder.DropIndex(
                name: "IX_DiagramViews_ProjectId_OwnerUserId",
                table: "DiagramViews");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "OwnerUserId",
                table: "DiagramViews");
        }
    }
}
