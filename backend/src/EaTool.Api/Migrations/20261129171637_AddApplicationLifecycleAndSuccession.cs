using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationLifecycleAndSuccession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedGoLiveDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedIntroductionStartDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedPhaseOutStartDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "PlannedRetirementDate",
                table: "ApplicationAssessments",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "RetiredWithoutSuccessor",
                table: "ApplicationAssessments",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ApplicationSuccessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    PredecessorElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    SuccessorElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    Scope = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApplicationSuccessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApplicationSuccessions_ModelElements_PredecessorElementId",
                        column: x => x.PredecessorElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationSuccessions_ModelElements_SuccessorElementId",
                        column: x => x.SuccessorElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationSuccessions_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ApplicationSuccessions_Users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ApplicationSuccessions_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_CreatedByUserId",
                table: "ApplicationSuccessions",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_PredecessorElementId",
                table: "ApplicationSuccessions",
                column: "PredecessorElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_Project_Predecessor",
                table: "ApplicationSuccessions",
                columns: new[] { "ProjectId", "PredecessorElementId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_Project_Predecessor_Successor",
                table: "ApplicationSuccessions",
                columns: new[] { "ProjectId", "PredecessorElementId", "SuccessorElementId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_Project_Successor",
                table: "ApplicationSuccessions",
                columns: new[] { "ProjectId", "SuccessorElementId" });

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_SuccessorElementId",
                table: "ApplicationSuccessions",
                column: "SuccessorElementId");

            migrationBuilder.CreateIndex(
                name: "IX_ApplicationSuccessions_UpdatedByUserId",
                table: "ApplicationSuccessions",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ApplicationSuccessions");

            migrationBuilder.DropColumn(
                name: "PlannedGoLiveDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "PlannedIntroductionStartDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "PlannedPhaseOutStartDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "PlannedRetirementDate",
                table: "ApplicationAssessments");

            migrationBuilder.DropColumn(
                name: "RetiredWithoutSuccessor",
                table: "ApplicationAssessments");
        }
    }
}
