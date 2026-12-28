using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddPhotoIntakeAndEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "EventId",
                table: "Photos",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<string>(
                name: "EditLayoutJson",
                table: "Photos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditNote",
                table: "Photos",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditRequestedAt",
                table: "Photos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAt",
                table: "Photos",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditedById",
                table: "Photos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditedFile",
                table: "Photos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EditedPreviewFile",
                table: "Photos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FileSize",
                table: "Photos",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Photos",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "OrderId",
                table: "Photos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreviewFile",
                table: "Photos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContentText",
                table: "Orders",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Photos_OrderId",
                table: "Photos",
                column: "OrderId");

            migrationBuilder.AddForeignKey(
                name: "FK_Photos_Orders_OrderId",
                table: "Photos",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Photos_Orders_OrderId",
                table: "Photos");

            migrationBuilder.DropIndex(
                name: "IX_Photos_OrderId",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditLayoutJson",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditNote",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditRequestedAt",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditedAt",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditedById",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditedFile",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "EditedPreviewFile",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "FileSize",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "PreviewFile",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "ContentText",
                table: "Orders");

            migrationBuilder.AlterColumn<Guid>(
                name: "EventId",
                table: "Photos",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
