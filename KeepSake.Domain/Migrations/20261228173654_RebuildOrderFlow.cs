using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations
{
    /// <inheritdoc />
    public partial class RebuildOrderFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrderItemId",
                table: "Proofs",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BalanceRequestedAt",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContentSentAt",
                table: "Orders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryCost",
                table: "Orders",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DesignKind",
                table: "OrderItems",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceItemId",
                table: "OrderItems",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Enquiries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    ProductName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Quantity = table.Column<int>(type: "integer", nullable: true),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AnsweredAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Enquiries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrderLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrderId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderLinks_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Proofs_OrderItemId",
                table: "Proofs",
                column: "OrderItemId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_SourceItemId",
                table: "OrderItems",
                column: "SourceItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Enquiries_CreatedAt",
                table: "Enquiries",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLinks_OrderId",
                table: "OrderLinks",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLinks_TokenHash",
                table: "OrderLinks",
                column: "TokenHash",
                unique: true);

            // Existing orders move to the step that matches their proofs, Travel Book and payments.
            // Until now a proof belonged to the whole order, so it goes to the order's first product with a designer.
            migrationBuilder.Sql("""
                UPDATE "OrderItems" i SET "DesignKind" = 1 FROM "Products" p WHERE p."Id" = i."ProductId" AND p."Type" = 3;

                UPDATE "Proofs" pr SET "OrderItemId" = (
                    SELECT i."Id" FROM "OrderItems" i WHERE i."OrderId" = pr."OrderId" ORDER BY i."DesignKind", i."CreatedAt", i."Id" LIMIT 1);

                -- Before this change the balance was asked without delivery, so those orders owe nothing more for it.
                UPDATE "Orders" o SET "DeliveryCost" = 0, "BalanceRequestedAt" = COALESCE(o."UpdatedAt", o."CreatedAt")
                WHERE o."Status" IN (2, 3, 4, 5, 6)
                   OR EXISTS (SELECT 1 FROM "Payments" y WHERE y."OrderId" = o."Id" AND y."Purpose" = 1 AND y."Status" = 1);

                UPDATE "Orders" o SET "ContentSentAt" = COALESCE(o."UpdatedAt", o."CreatedAt")
                WHERE o."Status" IN (1, 2, 3, 4, 5, 6)
                  AND (o."DesignerId" IS NOT NULL OR EXISTS (SELECT 1 FROM "Proofs" pr WHERE pr."OrderId" = o."Id"));

                WITH items AS (
                    SELECT i."OrderId", i."DesignKind" AS kind,
                           (SELECT pr."Status" FROM "Proofs" pr WHERE pr."OrderItemId" = i."Id" ORDER BY pr."RevisionNumber" DESC LIMIT 1) AS proof,
                           EXISTS (SELECT 1 FROM "TravelBooks" b WHERE b."OrderId" = i."OrderId" AND b."Status" = 1) AS book_sent
                    FROM "OrderItems" i
                ), stages AS (
                    SELECT o."Id",
                           COALESCE((SELECT bool_and(CASE WHEN x.kind = 1 THEN x.book_sent ELSE x.proof = 1 AND x.proof IS NOT NULL END) FROM items x WHERE x."OrderId" = o."Id"), false) AS designed,
                           COALESCE((SELECT bool_or(x.kind = 0 AND x.proof = 0) FROM items x WHERE x."OrderId" = o."Id"), false) AS to_review,
                           COALESCE((SELECT bool_or(x.kind = 0) FROM items x WHERE x."OrderId" = o."Id"), false) AS has_designer,
                           EXISTS (SELECT 1 FROM "Payments" y WHERE y."OrderId" = o."Id" AND y."Purpose" = 1 AND y."Status" = 1) AS balance_paid
                    FROM "Orders" o
                )
                UPDATE "Orders" o SET "Status" = CASE
                    WHEN o."Status" = 0 THEN 0
                    WHEN o."Status" = 4 THEN 6
                    WHEN o."Status" = 6 THEN 8
                    WHEN o."Status" = 7 THEN 9
                    WHEN s.designed AND s.balance_paid THEN 5
                    WHEN s.designed THEN 4
                    WHEN s.to_review THEN 3
                    WHEN s.has_designer AND o."ContentSentAt" IS NULL THEN 1
                    ELSE 2 END
                FROM stages s WHERE s."Id" = o."Id";
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_Proofs_OrderItems_OrderItemId",
                table: "Proofs",
                column: "OrderItemId",
                principalTable: "OrderItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE "Orders" SET "Status" = CASE "Status"
                    WHEN 0 THEN 0 WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 1 WHEN 4 THEN 2 WHEN 5 THEN 5 WHEN 6 THEN 4 WHEN 7 THEN 4 WHEN 8 THEN 6 ELSE 7 END;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Proofs_OrderItems_OrderItemId",
                table: "Proofs");

            migrationBuilder.DropTable(
                name: "Enquiries");

            migrationBuilder.DropTable(
                name: "OrderLinks");

            migrationBuilder.DropIndex(
                name: "IX_Proofs_OrderItemId",
                table: "Proofs");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_SourceItemId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "OrderItemId",
                table: "Proofs");

            migrationBuilder.DropColumn(
                name: "BalanceRequestedAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "ContentSentAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DeliveryCost",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "DesignKind",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "SourceItemId",
                table: "OrderItems");
        }
    }
}
