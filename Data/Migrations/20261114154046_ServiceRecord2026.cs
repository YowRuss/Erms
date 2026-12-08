using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <summary>
    /// Corrected 2026-11-15. The first version failed on MySQL 8.0.16+ with ERROR 3818 (CHECK on an
    /// AUTO_INCREMENT column) and, because MySQL commits each DDL statement on its own, left
    /// ServiceRecords.Remarks behind without a history row. This version adds Remarks only when it is
    /// missing and creates ServiceRecordTemplate without the CHECK; 20261115124500_ServiceRecordTemplateSingleRow
    /// then makes Id a plain key and adds CK_ServiceRecordTemplate_Single.
    /// Apply with Update-Database, Database.Migrate() or a migration bundle; not with an -Idempotent script
    /// (MySQL cannot create a procedure inside the script's own MIGRATION_PROCEDURE).
    /// </summary>
    public partial class ServiceRecord2026 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Equivalent of AddColumn<string>("Remarks", "ServiceRecords", "varchar(255)", nullable: true),
            // skipped when a failed earlier run already added it. Keeps any Remarks HR has saved since.
            migrationBuilder.Sql("DROP PROCEDURE IF EXISTS `ERMS_SR2026_ADD_REMARKS`;");
            migrationBuilder.Sql(
                """
                CREATE PROCEDURE `ERMS_SR2026_ADD_REMARKS`()
                BEGIN
                    IF NOT EXISTS (
                        SELECT 1 FROM information_schema.COLUMNS
                        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'ServiceRecords' AND COLUMN_NAME = 'Remarks') THEN
                        ALTER TABLE `ServiceRecords` ADD `Remarks` varchar(255) CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_as_ci NULL;
                    END IF;
                END;
                """);
            migrationBuilder.Sql("CALL `ERMS_SR2026_ADD_REMARKS`();");
            migrationBuilder.Sql("DROP PROCEDURE `ERMS_SR2026_ADD_REMARKS`;");

            migrationBuilder.CreateTable(
                name: "ServiceRecordTemplate",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Line1 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Line2 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Line3 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Line4 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Line5 = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Title = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    NameNote = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CertificationText = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IssuedText = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    NothingFollows = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    CertifiedCorrect = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SealNote = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SignatoryName = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    SignatoryPosition = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    PreparedBy = table.Column<string>(type: "varchar(150)", maxLength: 150, nullable: true, collation: "utf8mb4_0900_as_ci")
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UseDitto = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    UpdatedById = table.Column<int>(type: "int", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ServiceRecordTemplate", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ServiceRecordTemplate_Users_UpdatedById",
                        column: x => x.UpdatedById,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                })
                .Annotation("MySql:CharSet", "utf8mb4")
                .Annotation("Relational:Collation", "utf8mb4_0900_as_ci");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRecordTemplate_UpdatedById",
                table: "ServiceRecordTemplate",
                column: "UpdatedById");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ServiceRecordTemplate");

            migrationBuilder.DropColumn(
                name: "Remarks",
                table: "ServiceRecords");
        }
    }
}
