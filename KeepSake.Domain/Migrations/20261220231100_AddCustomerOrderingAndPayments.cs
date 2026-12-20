using KeepSake.Domain;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations;

[DbContext(typeof(KeepSakeDbContext))]
[Migration("20261220231100_AddCustomerOrderingAndPayments")]
public sealed class AddCustomerOrderingAndPayments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CustomerName",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "CustomerEmail",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "CustomerPhone",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "EventName",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<DateTime>(
            name: "EventDate",
            table: "Orders",
            type: "timestamp with time zone",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DeliveryAddress",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DeliveryCity",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DeliveryState",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DeliveryPostalCode",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "DeliveryCountry",
            table: "Orders",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "TrackingTokenHash",
            table: "Orders",
            type: "text",
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE "Orders" AS order_row
            SET "CustomerName" = COALESCE(user_row."FullName", ''),
                "CustomerEmail" = COALESCE(user_row."Email", '')
            FROM "AspNetUsers" AS user_row
            WHERE order_row."CustomerId" = user_row."Id";
            UPDATE "Orders"
            SET "CustomerName" = COALESCE("CustomerName", ''),
                "CustomerEmail" = COALESCE("CustomerEmail", '');
            """);

        migrationBuilder.AlterColumn<string>(
            name: "CustomerName",
            table: "Orders",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);
        migrationBuilder.AlterColumn<string>(
            name: "CustomerEmail",
            table: "Orders",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "text",
            oldNullable: true);
        migrationBuilder.AddColumn<string>(
            name: "OptionsJson",
            table: "OrderItems",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'[]'::jsonb");
        migrationBuilder.AddColumn<string>(
            name: "AuthorizationUrl",
            table: "Payments",
            type: "text",
            nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "Currency",
            table: "Payments",
            type: "text",
            nullable: false,
            defaultValue: "NGN");
        migrationBuilder.CreateIndex(
            name: "IX_Payments_Reference",
            table: "Payments",
            column: "Reference");
        migrationBuilder.CreateIndex(
            name: "IX_Orders_TrackingTokenHash",
            table: "Orders",
            column: "TrackingTokenHash",
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_Payments_OrderId_Purpose",
            table: "Payments",
            columns: new[] { "OrderId", "Purpose" },
            unique: true,
            filter: "\"Status\" = 0");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_Payments_Reference", table: "Payments");
        migrationBuilder.DropIndex(name: "IX_Orders_TrackingTokenHash", table: "Orders");
        migrationBuilder.DropIndex(name: "IX_Payments_OrderId_Purpose", table: "Payments");
        migrationBuilder.DropColumn(name: "CustomerName", table: "Orders");
        migrationBuilder.DropColumn(name: "CustomerEmail", table: "Orders");
        migrationBuilder.DropColumn(name: "CustomerPhone", table: "Orders");
        migrationBuilder.DropColumn(name: "EventName", table: "Orders");
        migrationBuilder.DropColumn(name: "EventDate", table: "Orders");
        migrationBuilder.DropColumn(name: "DeliveryAddress", table: "Orders");
        migrationBuilder.DropColumn(name: "DeliveryCity", table: "Orders");
        migrationBuilder.DropColumn(name: "DeliveryState", table: "Orders");
        migrationBuilder.DropColumn(name: "DeliveryPostalCode", table: "Orders");
        migrationBuilder.DropColumn(name: "DeliveryCountry", table: "Orders");
        migrationBuilder.DropColumn(name: "TrackingTokenHash", table: "Orders");
        migrationBuilder.DropColumn(name: "OptionsJson", table: "OrderItems");
        migrationBuilder.DropColumn(name: "Currency", table: "Payments");
        migrationBuilder.DropColumn(name: "AuthorizationUrl", table: "Payments");
    }
}
