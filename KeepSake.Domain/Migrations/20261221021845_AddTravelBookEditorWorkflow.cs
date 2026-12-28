using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddTravelBookEditorWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TravelBookPages_TravelBookId",
                table: "TravelBookPages");

            migrationBuilder.AddColumn<int>(
                name: "PageCount",
                table: "TravelBooks",
                type: "integer",
                nullable: false,
                defaultValue: 24);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "TravelBooks",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedAt",
                table: "TravelBooks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TravelBooks_OrderId",
                table: "TravelBooks",
                column: "OrderId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TravelBookPages_TravelBookId_PageNumber",
                table: "TravelBookPages",
                columns: new[] { "TravelBookId", "PageNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TravelBooks_OrderId",
                table: "TravelBooks");

            migrationBuilder.DropIndex(
                name: "IX_TravelBookPages_TravelBookId_PageNumber",
                table: "TravelBookPages");

            migrationBuilder.DropColumn(
                name: "PageCount",
                table: "TravelBooks");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "TravelBooks");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "TravelBooks");

            migrationBuilder.CreateIndex(
                name: "IX_TravelBookPages_TravelBookId",
                table: "TravelBookPages",
                column: "TravelBookId");
        }
    }
}
