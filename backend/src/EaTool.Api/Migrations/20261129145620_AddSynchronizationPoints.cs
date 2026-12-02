using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSynchronizationPoints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SynchronizationPoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourcePlateauElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetPlateauElementId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ApproverUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApproverName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SynchronizationPoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_ModelElements_ElementId",
                        column: x => x.ElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_ModelElements_SourcePlateauElementId",
                        column: x => x.SourcePlateauElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_ModelElements_TargetPlateauElementId",
                        column: x => x.TargetPlateauElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_Users_ApproverUserId",
                        column: x => x.ApproverUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SynchronizationPoints_Users_UpdatedByUserId",
                        column: x => x.UpdatedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SynchronizationPointCriteria",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SynchronizationPointId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Condition = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ResponsibleTeamId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResponsibleUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResponsibleName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DeliverableElementId = table.Column<Guid>(type: "uuid", nullable: true),
                    AcceptanceNote = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    IsFulfilled = table.Column<bool>(type: "boolean", nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedByDisplayNameSnapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SynchronizationPointCriteria", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_ModelElements_DeliverableEleme~",
                        column: x => x.DeliverableElementId,
                        principalTable: "ModelElements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_SynchronizationPoints_Synchron~",
                        column: x => x.SynchronizationPointId,
                        principalTable: "SynchronizationPoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_Teams_ResponsibleTeamId",
                        column: x => x.ResponsibleTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_Users_ConfirmedByUserId",
                        column: x => x.ConfirmedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_SynchronizationPointCriteria_Users_ResponsibleUserId",
                        column: x => x.ResponsibleUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_ConfirmedByUserId",
                table: "SynchronizationPointCriteria",
                column: "ConfirmedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_DeliverableElementId",
                table: "SynchronizationPointCriteria",
                column: "DeliverableElementId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_ProjectId",
                table: "SynchronizationPointCriteria",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_ResponsibleTeamId",
                table: "SynchronizationPointCriteria",
                column: "ResponsibleTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_ResponsibleUserId",
                table: "SynchronizationPointCriteria",
                column: "ResponsibleUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPointCriteria_SynchronizationPointId_SortOrd~",
                table: "SynchronizationPointCriteria",
                columns: new[] { "SynchronizationPointId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_ApproverUserId",
                table: "SynchronizationPoints",
                column: "ApproverUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_ElementId",
                table: "SynchronizationPoints",
                column: "ElementId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_ProjectId",
                table: "SynchronizationPoints",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_SourcePlateauElementId",
                table: "SynchronizationPoints",
                column: "SourcePlateauElementId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_TargetPlateauElementId",
                table: "SynchronizationPoints",
                column: "TargetPlateauElementId");

            migrationBuilder.CreateIndex(
                name: "IX_SynchronizationPoints_UpdatedByUserId",
                table: "SynchronizationPoints",
                column: "UpdatedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SynchronizationPointCriteria");

            migrationBuilder.DropTable(
                name: "SynchronizationPoints");
        }
    }
}
