using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations
{
    /// <inheritdoc />
    public partial class AddPhotographerInvites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PhotographerInviteId",
                table: "Photos",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotographerName",
                table: "Photos",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PhotographerInvites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: true),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: true),
                    PhotographerName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PhotographerInvites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PhotographerInvites_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PhotographerInvites_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_PhotographerInviteId",
                table: "Photos",
                column: "PhotographerInviteId");

            migrationBuilder.CreateIndex(
                name: "IX_PhotographerInvites_EventId",
                table: "PhotographerInvites",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_PhotographerInvites_OrderId",
                table: "PhotographerInvites",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PhotographerInvites_TokenHash",
                table: "PhotographerInvites",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PhotographerInvites");

            migrationBuilder.DropIndex(
                name: "IX_Photos_PhotographerInviteId",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "PhotographerInviteId",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "PhotographerName",
                table: "Photos");
        }
    }
}
