using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSalaryMatrixAndStepHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmployeeStepHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    PositionId = table.Column<int>(type: "int", nullable: true),
                    Step = table.Column<int>(type: "int", nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Reason = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Remarks = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    GrantedById = table.Column<int>(type: "int", nullable: true),
                    GrantedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeStepHistory", x => x.Id);
                    table.CheckConstraint("CK_EmployeeStepHistory_Reason", "`Reason` IN ('INITIAL', 'LENGTH', 'MERIT', 'PROMOTION', 'CORRECTION')");
                    table.CheckConstraint("CK_EmployeeStepHistory_Step", "`Step` BETWEEN 1 AND 8");
                    table.ForeignKey(
                        name: "FK_EmployeeStepHistory_Positions_PositionId",
                        column: x => x.PositionId,
                        principalTable: "Positions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmployeeStepHistory_Users_GrantedById",
                        column: x => x.GrantedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_EmployeeStepHistory_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.CreateTable(
                name: "SalaryMatrices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Source = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CreatedById = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalaryMatrices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SalaryMatrices_Users_CreatedById",
                        column: x => x.CreatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.CreateTable(
                name: "SalarySettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    StepIntervalMonths = table.Column<int>(type: "int", nullable: false),
                    MaxStep = table.Column<int>(type: "int", nullable: false),
                    LastScanAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    LastScanEligible = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalarySettings", x => x.Id);
                    table.CheckConstraint("CK_SalarySettings_MaxStep", "`MaxStep` BETWEEN 1 AND 8");
                    table.CheckConstraint("CK_SalarySettings_StepIntervalMonths", "`StepIntervalMonths` BETWEEN 1 AND 120");
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.CreateTable(
                name: "SalaryMatrixCells",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    SalaryMatrixId = table.Column<int>(type: "int", nullable: false),
                    SalaryGrade = table.Column<int>(type: "int", nullable: false),
                    Step = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(15,2)", precision: 15, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalaryMatrixCells", x => x.Id);
                    table.CheckConstraint("CK_SalaryMatrixCells_Amount", "`Amount` > 0");
                    table.CheckConstraint("CK_SalaryMatrixCells_SalaryGrade", "`SalaryGrade` BETWEEN 1 AND 33");
                    table.CheckConstraint("CK_SalaryMatrixCells_Step", "`Step` BETWEEN 1 AND 8");
                    table.ForeignKey(
                        name: "FK_SalaryMatrixCells_SalaryMatrices_SalaryMatrixId",
                        column: x => x.SalaryMatrixId,
                        principalTable: "SalaryMatrices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeStepHistory_GrantedById",
                table: "EmployeeStepHistory",
                column: "GrantedById");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeStepHistory_PositionId",
                table: "EmployeeStepHistory",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeStepHistory_UserId_EffectiveFrom",
                table: "EmployeeStepHistory",
                columns: new[] { "UserId", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalaryMatrices_CreatedById",
                table: "SalaryMatrices",
                column: "CreatedById");

            migrationBuilder.CreateIndex(
                name: "IX_SalaryMatrices_EffectiveFrom",
                table: "SalaryMatrices",
                column: "EffectiveFrom",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SalaryMatrixCells_SalaryMatrixId_SalaryGrade_Step",
                table: "SalaryMatrixCells",
                columns: new[] { "SalaryMatrixId", "SalaryGrade", "Step" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmployeeStepHistory");

            migrationBuilder.DropTable(
                name: "SalaryMatrixCells");

            migrationBuilder.DropTable(
                name: "SalarySettings");

            migrationBuilder.DropTable(
                name: "SalaryMatrices");
        }
    }
}
