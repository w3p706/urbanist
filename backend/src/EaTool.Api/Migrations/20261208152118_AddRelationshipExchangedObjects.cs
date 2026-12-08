using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddRelationshipExchangedObjects : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RelationshipExchangedObjects",
                columns: table => new
                {
                    RelationshipId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RelationshipExchangedObjects", x => new { x.RelationshipId, x.ElementId });
                    table.ForeignKey(
                        name: "FK_RelationshipExchangedObjects_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RelationshipExchangedObjects_ModelRelationships_Relationshi~",
                        column: x => x.RelationshipId,
                        principalTable: "ModelRelationships",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RelationshipExchangedObjects_ElementId",
                table: "RelationshipExchangedObjects",
                column: "ElementId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RelationshipExchangedObjects");
        }
    }
}
