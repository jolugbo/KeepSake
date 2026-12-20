using KeepSake.Domain;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KeepSake.Domain.Migrations;

[DbContext(typeof(KeepSakeDbContext))]
[Migration("20261220201000_AddLandingPageSettings")]
public sealed class AddLandingPageSettings : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SiteSettings",
            columns: table => new
            {
                Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_SiteSettings", x => x.Key));

        migrationBuilder.Sql("""
            INSERT INTO "SiteSettings" ("Key", "Value", "UpdatedAt")
            VALUES ('landing.template', 'editorial', now()),
                   ('landing.theme', 'light', now());
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "SiteSettings");
    }
}
