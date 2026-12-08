using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Erms.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddServiceRecordPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ServiceRecords_UserId",
                table: "ServiceRecords");

            migrationBuilder.AddColumn<int>(
                name: "PositionId",
                table: "ServiceRecords",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRecords_PositionId",
                table: "ServiceRecords",
                column: "PositionId");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRecords_UserId_DateFrom",
                table: "ServiceRecords",
                columns: new[] { "UserId", "DateFrom" });

            migrationBuilder.AddForeignKey(
                name: "FK_ServiceRecords_Positions_PositionId",
                table: "ServiceRecords",
                column: "PositionId",
                principalTable: "Positions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ServiceRecords_Positions_PositionId",
                table: "ServiceRecords");

            migrationBuilder.DropIndex(
                name: "IX_ServiceRecords_PositionId",
                table: "ServiceRecords");

            migrationBuilder.DropIndex(
                name: "IX_ServiceRecords_UserId_DateFrom",
                table: "ServiceRecords");

            migrationBuilder.DropColumn(
                name: "PositionId",
                table: "ServiceRecords");

            migrationBuilder.CreateIndex(
                name: "IX_ServiceRecords_UserId",
                table: "ServiceRecords",
                column: "UserId");
        }
    }
}
