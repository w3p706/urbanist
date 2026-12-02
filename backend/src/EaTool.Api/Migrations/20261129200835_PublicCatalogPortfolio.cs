using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class PublicCatalogPortfolio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CatalogOwner",
                table: "ModelElements",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogStandardStatus",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogStrategicRecommendation",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Owner",
                table: "CatalogVersions",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StandardStatus",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StrategicRecommendation",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CatalogOwner",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogStandardStatus",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogStrategicRecommendation",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "Owner",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "StandardStatus",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "StrategicRecommendation",
                table: "CatalogVersions");
        }
    }
}
