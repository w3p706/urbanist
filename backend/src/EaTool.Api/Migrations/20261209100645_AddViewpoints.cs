using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddViewpoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ViewpointId",
                table: "DiagramViews",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Viewpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Stakeholders = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Concerns = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Description = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    PurposesJson = table.Column<string>(type: "text", nullable: false),
                    ContentsJson = table.Column<string>(type: "text", nullable: false),
                    ElementTypesJson = table.Column<string>(type: "text", nullable: false),
                    RelationshipTypesJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Viewpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Viewpoints_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Viewpoints_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DiagramViews_ViewpointId",
                table: "DiagramViews",
                column: "ViewpointId");

            migrationBuilder.CreateIndex(
                name: "IX_Viewpoints_TenantId_NormalizedName",
                table: "Viewpoints",
                columns: new[] { "TenantId", "NormalizedName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Viewpoints_UpdatedByUserId",
                table: "Viewpoints",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Viewpoints");

            migrationBuilder.DropIndex(
                name: "IX_DiagramViews_ViewpointId",
                table: "DiagramViews");

            migrationBuilder.DropColumn(
                name: "ViewpointId",
                table: "DiagramViews");
        }
    }
}
