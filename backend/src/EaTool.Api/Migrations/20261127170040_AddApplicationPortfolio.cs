using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationPortfolio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ApplicationAssessments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManualRecommendation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ManualJustification = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ManualUpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ManualUpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    AnnualOperatingCost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    BusinessCriticality = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    LifecycleStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    OrganizationalUnit = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ApplicationCategory = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Owner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    LastAssessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LastAssessedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationAssessments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationAssessments_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationAssessments_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationAssessments_Users_LastAssessedByUserId",
                        column: x => x.LastAssessedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationAssessments_Users_ManualUpdatedByUserId",
                        column: x => x.ManualUpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PortfolioConfigs",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    BusinessThreshold = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    TechnicalThreshold = table.Column<decimal>(type: "numeric(6,4)", precision: 6, scale: 4, nullable: false),
                    InvestLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    MigrateLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SustainLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    RetireLabel = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    InvestBgColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    InvestPointColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MigrateBgColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MigratePointColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SustainBgColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    SustainPointColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RetireBgColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    RetirePointColor = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    DefaultSizeProperty = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    DefaultColorProperty = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    VisiblePropertiesJson = table.Column<string>(type: "text", nullable: true),
                    CurrencyCode = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ReviewIntervalMonths = table.Column<int>(type: "integer", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PortfolioConfigs", x => x.ProjectId);
                    table.ForeignKey(
                        name: "FK_PortfolioConfigs_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PortfolioConfigs_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PortfolioCriteria",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Dimension = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Weight = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PortfolioCriteria", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PortfolioCriteria_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PortfolioHistoryEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: true),
                    ElementTitleSnapshot = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ChangeType = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ChangedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChangedByDisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    PreviousValueJson = table.Column<string>(type: "text", nullable: false),
                    NewValueJson = table.Column<string>(type: "text", nullable: false),
                    Justification = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PortfolioHistoryEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PortfolioHistoryEntries_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PortfolioHistoryEntries_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PortfolioHistoryEntries_Users_ChangedByUserId",
                        column: x => x.ChangedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ApplicationCriterionScores",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssessmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CriterionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Score = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationCriterionScores", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationCriterionScores_ApplicationAssessments_Assessmen~",
                        column: x => x.AssessmentId,
                        principalTable: "ApplicationAssessments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationCriterionScores_PortfolioCriteria_CriterionId",
                        column: x => x.CriterionId,
                        principalTable: "PortfolioCriteria",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAssessments_ElementId",
                table: "ApplicationAssessments",
                column: "ElementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAssessments_LastAssessedByUserId",
                table: "ApplicationAssessments",
                column: "LastAssessedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAssessments_ManualUpdatedByUserId",
                table: "ApplicationAssessments",
                column: "ManualUpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationAssessments_ProjectId",
                table: "ApplicationAssessments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationCriterionScores_AssessmentId_CriterionId",
                table: "ApplicationCriterionScores",
                columns: new[] { "AssessmentId", "CriterionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationCriterionScores_CriterionId",
                table: "ApplicationCriterionScores",
                column: "CriterionId");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioConfigs_UpdatedByUserId",
                table: "PortfolioConfigs",
                column: "UpdatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioCriteria_Project_Dimension_Sort",
                table: "PortfolioCriteria",
                columns: new[] { "ProjectId", "Dimension", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioHistory_Project_ChangedAt",
                table: "PortfolioHistoryEntries",
                columns: new[] { "ProjectId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioHistory_Project_Element_ChangedAt",
                table: "PortfolioHistoryEntries",
                columns: new[] { "ProjectId", "ElementId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioHistoryEntries_ChangedByUserId",
                table: "PortfolioHistoryEntries",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_PortfolioHistoryEntries_ElementId",
                table: "PortfolioHistoryEntries",
                column: "ElementId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationCriterionScores");

            migrationBuilder.DropTable(
                name: "PortfolioConfigs");

            migrationBuilder.DropTable(
                name: "PortfolioHistoryEntries");

            migrationBuilder.DropTable(
                name: "ApplicationAssessments");

            migrationBuilder.DropTable(
                name: "PortfolioCriteria");
        }
    }
}
