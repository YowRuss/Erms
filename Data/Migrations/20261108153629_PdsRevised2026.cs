using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <inheritdoc />
    public partial class PdsRevised2026 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "TelephoneNo",
                table: "PdsPersonalInfo",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true,
                collation: "utf8mb4_0900_as_ci",
                oldClrType: typeof(string),
                oldType: "varchar(30)",
                oldMaxLength: 30,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.AddColumn<string>(
                name: "CivilStatusOther",
                table: "PdsPersonalInfo",
                type: "varchar(50)",
                maxLength: 50,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "PhilsysCardNo",
                table: "PdsPersonalInfo",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "UmidNo",
                table: "PdsPersonalInfo",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true,
                collation: "utf8mb4_0900_as_ci")
                .Annotation("MySql:CharSet", "utf8mb4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CivilStatusOther",
                table: "PdsPersonalInfo");

            migrationBuilder.DropColumn(
                name: "PhilsysCardNo",
                table: "PdsPersonalInfo");

            migrationBuilder.DropColumn(
                name: "UmidNo",
                table: "PdsPersonalInfo");

            migrationBuilder.AlterColumn<string>(
                name: "TelephoneNo",
                table: "PdsPersonalInfo",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true,
                collation: "utf8mb4_0900_as_ci",
                oldClrType: typeof(string),
                oldType: "varchar(100)",
                oldMaxLength: 100,
                oldNullable: true)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("Relational:Collation", "utf8mb4_0900_as_ci");
        }
    }
}
