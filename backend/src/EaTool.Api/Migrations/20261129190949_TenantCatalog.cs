using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class TenantCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CatalogDeprecated",
                table: "ModelElements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "CatalogEntryId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogPublisher",
                table: "ModelElements",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CatalogTenantId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CatalogVersion",
                table: "ModelElements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_ModelElements_ProjectId_Id",
                table: "ModelElements",
                columns: new[] { "ProjectId", "Id" });

            migrationBuilder.CreateTable(
                name: "CatalogEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "text", nullable: false),
                    ElementType = table.Column<string>(type: "text", nullable: false),
                    GlossaryKey = table.Column<string>(type: "text", nullable: true),
                    Deprecated = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogEntries", x => x.Id);
                    table.UniqueConstraint("AK_CatalogEntries_TenantId_Id", x => new { x.TenantId, x.Id });
                    table.ForeignKey(
                        name: "FK_CatalogEntries_ModelElements_ProjectId_SourceElementId",
                        columns: x => new { x.ProjectId, x.SourceElementId },
                        principalTable: "ModelElements",
                        principalColumns: new[] { "ProjectId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CatalogEntries_Projects_TenantId_ProjectId",
                        columns: x => new { x.TenantId, x.ProjectId },
                        principalTable: "Projects",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CatalogVersions",
                columns: table => new
                {
                    EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Alias = table.Column<string>(type: "text", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    Publisher = table.Column<string>(type: "text", nullable: false),
                    PublishedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogVersions", x => new { x.EntryId, x.Number });
                    table.ForeignKey(
                        name: "FK_CatalogVersions_CatalogEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "CatalogEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_CatalogTenantId_CatalogEntryId",
                table: "ModelElements",
                columns: new[] { "CatalogTenantId", "CatalogEntryId" });

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_CatalogTenantId_ProjectId",
                table: "ModelElements",
                columns: new[] { "CatalogTenantId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_ProjectId_CatalogEntryId",
                table: "ModelElements",
                columns: new[] { "ProjectId", "CatalogEntryId" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ModelElements_CatalogBinding",
                table: "ModelElements",
                sql: "(\"CatalogTenantId\" IS NULL) = (\"CatalogEntryId\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CatalogEntries_ProjectId_SourceElementId",
                table: "CatalogEntries",
                columns: new[] { "ProjectId", "SourceElementId" });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogEntries_SourceElementId",
                table: "CatalogEntries",
                column: "SourceElementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CatalogEntries_TenantId_GlossaryKey",
                table: "CatalogEntries",
                columns: new[] { "TenantId", "GlossaryKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CatalogEntries_TenantId_ProjectId",
                table: "CatalogEntries",
                columns: new[] { "TenantId", "ProjectId" });

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_CatalogEntries_CatalogTenantId_CatalogEntryId",
                table: "ModelElements",
                columns: new[] { "CatalogTenantId", "CatalogEntryId" },
                principalTable: "CatalogEntries",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_Projects_CatalogTenantId_ProjectId",
                table: "ModelElements",
                columns: new[] { "CatalogTenantId", "ProjectId" },
                principalTable: "Projects",
                principalColumns: new[] { "TenantId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_CatalogEntries_CatalogTenantId_CatalogEntryId",
                table: "ModelElements");

            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_Projects_CatalogTenantId_ProjectId",
                table: "ModelElements");

            migrationBuilder.DropTable(
                name: "CatalogVersions");

            migrationBuilder.DropTable(
                name: "CatalogEntries");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_ModelElements_ProjectId_Id",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_CatalogTenantId_CatalogEntryId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_CatalogTenantId_ProjectId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_ProjectId_CatalogEntryId",
                table: "ModelElements");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ModelElements_CatalogBinding",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogDeprecated",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogEntryId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogPublisher",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogTenantId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogVersion",
                table: "ModelElements");
        }
    }
}
