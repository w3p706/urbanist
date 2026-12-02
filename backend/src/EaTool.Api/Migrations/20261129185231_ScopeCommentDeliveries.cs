using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class ScopeCommentDeliveries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CommentProjectId",
                table: "EmailOutboxMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CommentRecipientId",
                table: "EmailOutboxMessages",
                type: "uuid",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "EmailOutboxMessages" m
                SET "CommentRecipientId" = u."Id", "CommentProjectId" = p."Id"
                FROM "Users" u, "Projects" p
                WHERE m."Status" IN ('Pending', 'Processing')
                  AND m."ToEmail" = u."Email"
                  AND position('/projects/' || p."Id"::text in m."TextBody") > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CommentProjectId",
                table: "EmailOutboxMessages");

            migrationBuilder.DropColumn(
                name: "CommentRecipientId",
                table: "EmailOutboxMessages");
        }
    }
}
