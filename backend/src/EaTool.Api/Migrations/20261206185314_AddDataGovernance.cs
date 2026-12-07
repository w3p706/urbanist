using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EaTool.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddDataGovernance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CrudFlags",
                table: "ModelRelationships",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsSystemOfRecord",
                table: "ModelRelationships",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CatalogDataClassification",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CatalogDataContainsPersonalData",
                table: "ModelElements",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CatalogDataGranularity",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataAvailability",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataClassification",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataConfidentiality",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DataContainsPersonalData",
                table: "ModelElements",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataDeletionMechanism",
                table: "ModelElements",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataGranularity",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataIntegrity",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DataIsSensitive",
                table: "ModelElements",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataLegalBasis",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataResidency",
                table: "ModelElements",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DataRetentionMonths",
                table: "ModelElements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataRetentionTrigger",
                table: "ModelElements",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataSensitiveCategory",
                table: "ModelElements",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DataStewardUserId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DataSystemOfRecordElementId",
                table: "ModelElements",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataClassification",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DataContainsPersonalData",
                table: "CatalogVersions",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DataGranularity",
                table: "CatalogVersions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_DataStewardUserId",
                table: "ModelElements",
                column: "DataStewardUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ModelElements_DataSystemOfRecordElementId",
                table: "ModelElements",
                column: "DataSystemOfRecordElementId");

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_ModelElements_DataSystemOfRecordElementId",
                table: "ModelElements",
                column: "DataSystemOfRecordElementId",
                principalTable: "ModelElements",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_ModelElements_Users_DataStewardUserId",
                table: "ModelElements",
                column: "DataStewardUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_ModelElements_DataSystemOfRecordElementId",
                table: "ModelElements");

            migrationBuilder.DropForeignKey(
                name: "FK_ModelElements_Users_DataStewardUserId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_DataStewardUserId",
                table: "ModelElements");

            migrationBuilder.DropIndex(
                name: "IX_ModelElements_DataSystemOfRecordElementId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CrudFlags",
                table: "ModelRelationships");

            migrationBuilder.DropColumn(
                name: "IsSystemOfRecord",
                table: "ModelRelationships");

            migrationBuilder.DropColumn(
                name: "CatalogDataClassification",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogDataContainsPersonalData",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "CatalogDataGranularity",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataAvailability",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataClassification",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataConfidentiality",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataContainsPersonalData",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataDeletionMechanism",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataGranularity",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataIntegrity",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataIsSensitive",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataLegalBasis",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataResidency",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataRetentionMonths",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataRetentionTrigger",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataSensitiveCategory",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataStewardUserId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataSystemOfRecordElementId",
                table: "ModelElements");

            migrationBuilder.DropColumn(
                name: "DataClassification",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "DataContainsPersonalData",
                table: "CatalogVersions");

            migrationBuilder.DropColumn(
                name: "DataGranularity",
                table: "CatalogVersions");
        }
    }
}
