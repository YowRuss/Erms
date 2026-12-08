using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaveSalarySnapshot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "SalaryAsOf",
                table: "LeaveApplications",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SalaryGrade",
                table: "LeaveApplications",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SalarySpansIncrement",
                table: "LeaveApplications",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "SalaryStep",
                table: "LeaveApplications",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SalaryAsOf",
                table: "LeaveApplications");

            migrationBuilder.DropColumn(
                name: "SalaryGrade",
                table: "LeaveApplications");

            migrationBuilder.DropColumn(
                name: "SalarySpansIncrement",
                table: "LeaveApplications");

            migrationBuilder.DropColumn(
                name: "SalaryStep",
                table: "LeaveApplications");
        }
    }
}
