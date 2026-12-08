using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <inheritdoc />
    public partial class Saln2025 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "SpouseName",
                table: "SalnInfo",
                newName: "DeclarantAgency");

            migrationBuilder.AlterColumn<decimal>(
                name: "CurrentFairMarketValue",
                table: "SalnRealProperties",
                type: "decimal(15,2)",
                precision: 15,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(15,2)",
                oldPrecision: 15,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "AssessedValue",
                table: "SalnRealProperties",
                type: "decimal(15,2)",
                precision: 15,
                scale: 2,
                nullable: true,
                oldClrType: typeof(decimal),
                oldType: "decimal(15,2)",
                oldPrecision: 15,
                oldScale: 2);

            migrationBuilder.AddColumn<string>(
                name: "ComplianceType",
                table: "SalnInfo",
                type: "varchar(15)",
                maxLength: 15,
                nullable: false,
                defaultValue: "",
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateOnly>(
                name: "DateAccomplished",
                table: "SalnInfo",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeclarantIdDateIssued",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeclarantIdNo",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeclarantIdType",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "DeclarantPosition",
                table: "SalnInfo",
                type: "varchar(150)",
                maxLength: 150,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "OtherSpouses",
                table: "SalnInfo",
                type: "varchar(500)",
                maxLength: 500,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseFamilyName",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseFirstName",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseIdDateIssued",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseIdNo",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseIdType",
                table: "SalnInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "SpouseMiddleInitial",
                table: "SalnInfo",
                type: "varchar(10)",
                maxLength: 10,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "SalnInfo",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ComplianceType",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "DateAccomplished",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "DeclarantIdDateIssued",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "DeclarantIdNo",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "DeclarantIdType",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "DeclarantPosition",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "OtherSpouses",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseFamilyName",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseFirstName",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseIdDateIssued",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseIdNo",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseIdType",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SpouseMiddleInitial",
                table: "SalnInfo");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "SalnInfo");

            migrationBuilder.RenameColumn(
                name: "DeclarantAgency",
                table: "SalnInfo",
                newName: "SpouseName");

            migrationBuilder.AlterColumn<decimal>(
                name: "CurrentFairMarketValue",
                table: "SalnRealProperties",
                type: "decimal(15,2)",
                precision: 15,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(15,2)",
                oldPrecision: 15,
                oldScale: 2,
                oldNullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "AssessedValue",
                table: "SalnRealProperties",
                type: "decimal(15,2)",
                precision: 15,
                scale: 2,
                nullable: false,
                defaultValue: 0m,
                oldClrType: typeof(decimal),
                oldType: "decimal(15,2)",
                oldPrecision: 15,
                oldScale: 2,
                oldNullable: true);
        }
    }
}
