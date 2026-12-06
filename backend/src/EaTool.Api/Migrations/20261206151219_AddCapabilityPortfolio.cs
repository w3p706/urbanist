using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCapabilityPortfolio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CatalogCapabilityDifferentiation",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogCapabilityDomainRole",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CatalogCapabilityStrategicImportance",
                table: "ModelElements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CapabilityDifferentiation",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CapabilityDomainRole",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CapabilityStrategicImportance",
                table: "CatalogVersions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CapabilityAssessments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    DomainRole = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Differentiation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    PaceLayer = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    SourcingStrategy = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    StrategicImportance = table.Column<int>(type: "integer", nullable: true),
                    ProcessMaturity = table.Column<int>(type: "integer", nullable: true),
                    TargetProcessMaturity = table.Column<int>(type: "integer", nullable: true),
                    DataQualityMaturity = table.Column<int>(type: "integer", nullable: true),
                    TargetDataQualityMaturity = table.Column<int>(type: "integer", nullable: true),
                    SkillsPeopleMaturity = table.Column<int>(type: "integer", nullable: true),
                    TargetSkillsPeopleMaturity = table.Column<int>(type: "integer", nullable: true),
                    AutomationMaturity = table.Column<int>(type: "integer", nullable: true),
                    TargetAutomationMaturity = table.Column<int>(type: "integer", nullable: true),
                    MeasurabilityMaturity = table.Column<int>(type: "integer", nullable: true),
                    TargetMeasurabilityMaturity = table.Column<int>(type: "integer", nullable: true),
                    TechnologyMaturityOverride = table.Column<int>(type: "integer", nullable: true),
                    TargetTechnologyMaturity = table.Column<int>(type: "integer", nullable: true),
                    LastAssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastAssessedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CapabilityAssessments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CapabilityAssessments_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CapabilityAssessments_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CapabilityAssessments_Users_LastAssessedByUserId",
                        column: x => x.LastAssessedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CapabilityPlateauDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlateauElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    Decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Rationale = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CapabilityPlateauDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CapabilityPlateauDecisions_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CapabilityPlateauDecisions_ModelElements_PlateauElementId",
                        column: x => x.PlateauElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CapabilityPlateauDecisions_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CapabilityPlateauDecisions_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityAssessments_ElementId",
                table: "CapabilityAssessments",
                column: "ElementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityAssessments_LastAssessedByUserId",
                table: "CapabilityAssessments",
                column: "LastAssessedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityAssessments_ProjectId",
                table: "CapabilityAssessments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityPlateauDecisions_ElementId",
                table: "CapabilityPlateauDecisions",
                column: "ElementId");

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityPlateauDecisions_PlateauElementId",
                table: "CapabilityPlateauDecisions",
                column: "PlateauElementId");

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityPlateauDecisions_Project_Element_Plateau",
                table: "CapabilityPlateauDecisions",
                columns: new[] { "ProjectId", "ElementId", "PlateauElementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CapabilityPlateauDecisions_UpdatedByUserId",
                table: "CapabilityPlateauDecisions",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CapabilityAssessments");

            migrationBuilder.DropTable(
                name: "CapabilityPlateauDecisions");

            migrationBuilder.DropColumn(
                name: "CatalogCapabilityDifferentiation",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogCapabilityDomainRole",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogCapabilityStrategicImportance",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CapabilityDifferentiation",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "CapabilityDomainRole",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "CapabilityStrategicImportance",
                table: "CatalogVersions");
        }
    }
}
