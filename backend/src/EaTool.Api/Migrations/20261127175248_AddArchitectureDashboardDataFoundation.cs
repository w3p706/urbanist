using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddArchitectureDashboardDataFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ActivePlateauElementId",
                table: "PortfolioConfigs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "LastReviewedAt",
                table: "ModelElements",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LastReviewedByUserId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TechnologyStandardStatus",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "VendorSupportEndDate",
                table: "ModelElements",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ActualIntroductionDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ActualRetirementDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "EndOfLifeDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApplicationExceptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Rationale = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ExpiresAt = table.Column<DateOnly>(type: "date", nullable: true),
                    LinkedElementId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedAt = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationExceptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationExceptions_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationExceptions_ModelElements_LinkedElementId",
                        column: x => x.LinkedElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationExceptions_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationExceptions_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationExceptions_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationPlateauStatuses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlateauElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationPlateauStatuses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationPlateauStatuses_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationPlateauStatuses_ModelElements_PlateauElementId",
                        column: x => x.PlateauElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationPlateauStatuses_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationPlateauStatuses_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioConfigs_ActivePlateauElementId",
                table: "PortfolioConfigs",
                column: "ActivePlateauElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_LastReviewedByUserId",
                table: "ModelElements",
                column: "LastReviewedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationExceptions_CreatedByUserId",
                table: "ApplicationExceptions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationExceptions_ElementId",
                table: "ApplicationExceptions",
                column: "ElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationExceptions_LinkedElementId",
                table: "ApplicationExceptions",
                column: "LinkedElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationExceptions_Project_Element",
                table: "ApplicationExceptions",
                columns: new[] { "ProjectId", "ElementId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationExceptions_UpdatedByUserId",
                table: "ApplicationExceptions",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPlateauStatuses_ElementId",
                table: "ApplicationPlateauStatuses",
                column: "ElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPlateauStatuses_PlateauElementId",
                table: "ApplicationPlateauStatuses",
                column: "PlateauElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPlateauStatuses_Project_Element_Plateau",
                table: "ApplicationPlateauStatuses",
                columns: new[] { "ProjectId", "ElementId", "PlateauElementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationPlateauStatuses_UpdatedByUserId",
                table: "ApplicationPlateauStatuses",
                column: "UpdatedByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_Users_LastReviewedByUserId",
                table: "ModelElements",
                column: "LastReviewedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_PortfolioConfigs_ModelElements_ActivePlateauElementId",
                table: "PortfolioConfigs",
                column: "ActivePlateauElementId",
                principalTable: "ModelElements",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_Users_LastReviewedByUserId",
                table: "ModelElements");

            migrationBuilder.DropForeignKey(
                name: "FK_PortfolioConfigs_ModelElements_ActivePlateauElementId",
                table: "PortfolioConfigs");

            migrationBuilder.DropTable(
                name: "ApplicationExceptions");

            migrationBuilder.DropTable(
                name: "ApplicationPlateauStatuses");

            migrationBuilder.DropIndex(
                name: "IX_PortfolioConfigs_ActivePlateauElementId",
                table: "PortfolioConfigs");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_LastReviewedByUserId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "ActivePlateauElementId",
                table: "PortfolioConfigs");

            migrationBuilder.DropColumn(
                name: "LastReviewedAt",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "LastReviewedByUserId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "TechnologyStandardStatus",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "VendorSupportEndDate",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "ActualIntroductionDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "ActualRetirementDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "EndOfLifeDate",
                table: "ApplicationAssessments");
        }
    }
}
