using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class RelationshipEndpoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "TargetNodeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceNodeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "SourceEdgeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TargetEdgeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "TargetElementId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceElementId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "SourceRelationshipId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TargetRelationshipId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ViewEdges_SourceEdgeId",
                table: "ViewEdges",
                column: "SourceEdgeId");

            migrationBuilder.CreateIndex(
                name: "IX_ViewEdges_TargetEdgeId",
                table: "ViewEdges",
                column: "TargetEdgeId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ViewEdges_NotBetweenEdges",
                table: "ViewEdges",
                sql: "\"SourceEdgeId\" IS NULL OR \"TargetEdgeId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ViewEdges_SourceEndpoint",
                table: "ViewEdges",
                sql: "(\"SourceNodeId\" IS NULL) <> (\"SourceEdgeId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ViewEdges_TargetEndpoint",
                table: "ViewEdges",
                sql: "(\"TargetNodeId\" IS NULL) <> (\"TargetEdgeId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_ModelRelationships_SourceRelationshipId",
                table: "ModelRelationships",
                column: "SourceRelationshipId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelRelationships_TargetRelationshipId",
                table: "ModelRelationships",
                column: "TargetRelationshipId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModelRelationships_NotBetweenRelationships",
                table: "ModelRelationships",
                sql: "\"SourceRelationshipId\" IS NULL OR \"TargetRelationshipId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModelRelationships_SourceEndpoint",
                table: "ModelRelationships",
                sql: "(\"SourceElementId\" IS NULL) <> (\"SourceRelationshipId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModelRelationships_TargetEndpoint",
                table: "ModelRelationships",
                sql: "(\"TargetElementId\" IS NULL) <> (\"TargetRelationshipId\" IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_ModelRelationships_ModelRelationships_SourceRelationshipId",
                table: "ModelRelationships",
                column: "SourceRelationshipId",
                principalTable: "ModelRelationships",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ModelRelationships_ModelRelationships_TargetRelationshipId",
                table: "ModelRelationships",
                column: "TargetRelationshipId",
                principalTable: "ModelRelationships",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ViewEdges_ViewEdges_SourceEdgeId",
                table: "ViewEdges",
                column: "SourceEdgeId",
                principalTable: "ViewEdges",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ViewEdges_ViewEdges_TargetEdgeId",
                table: "ViewEdges",
                column: "TargetEdgeId",
                principalTable: "ViewEdges",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "InboxNotifications" WHERE "CommentId" IN (
                    SELECT "Id" FROM "ModelComments" WHERE "TargetType" = 'Relationship' AND "TargetId" IN (
                        SELECT "Id" FROM "ModelRelationships" WHERE "SourceRelationshipId" IS NOT NULL OR "TargetRelationshipId" IS NOT NULL
                    )
                );
                DELETE FROM "ModelComments" WHERE "ParentCommentId" IS NOT NULL AND "TargetType" = 'Relationship' AND "TargetId" IN (
                    SELECT "Id" FROM "ModelRelationships" WHERE "SourceRelationshipId" IS NOT NULL OR "TargetRelationshipId" IS NOT NULL
                );
                DELETE FROM "ModelComments" WHERE "TargetType" = 'Relationship' AND "TargetId" IN (
                    SELECT "Id" FROM "ModelRelationships" WHERE "SourceRelationshipId" IS NOT NULL OR "TargetRelationshipId" IS NOT NULL
                );
                DELETE FROM "ViewEdges" WHERE "SourceEdgeId" IS NOT NULL OR "TargetEdgeId" IS NOT NULL;
                DELETE FROM "ModelRelationships" WHERE "SourceRelationshipId" IS NOT NULL OR "TargetRelationshipId" IS NOT NULL;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_ModelRelationships_ModelRelationships_SourceRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.DropForeignKey(
                name: "FK_ModelRelationships_ModelRelationships_TargetRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.DropForeignKey(
                name: "FK_ViewEdges_ViewEdges_SourceEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropForeignKey(
                name: "FK_ViewEdges_ViewEdges_TargetEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropIndex(
                name: "IX_ViewEdges_SourceEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropIndex(
                name: "IX_ViewEdges_TargetEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ViewEdges_NotBetweenEdges",
                table: "ViewEdges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ViewEdges_SourceEndpoint",
                table: "ViewEdges");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ViewEdges_TargetEndpoint",
                table: "ViewEdges");

            migrationBuilder.DropIndex(
                name: "IX_ModelRelationships_SourceRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.DropIndex(
                name: "IX_ModelRelationships_TargetRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ModelRelationships_NotBetweenRelationships",
                table: "ModelRelationships");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ModelRelationships_SourceEndpoint",
                table: "ModelRelationships");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ModelRelationships_TargetEndpoint",
                table: "ModelRelationships");

            migrationBuilder.DropColumn(
                name: "SourceEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropColumn(
                name: "TargetEdgeId",
                table: "ViewEdges");

            migrationBuilder.DropColumn(
                name: "SourceRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.DropColumn(
                name: "TargetRelationshipId",
                table: "ModelRelationships");

            migrationBuilder.AlterColumn<Guid>(
                name: "TargetNodeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceNodeId",
                table: "ViewEdges",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "TargetElementId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "SourceElementId",
                table: "ModelRelationships",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
