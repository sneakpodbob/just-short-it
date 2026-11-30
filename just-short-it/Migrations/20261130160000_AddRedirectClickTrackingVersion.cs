using JustShortIt.Service;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace JustShortIt.Migrations;

[DbContext(typeof(JustShortItDbContext))]
[Migration("20261130160000_AddRedirectClickTrackingVersion")]
public class AddRedirectClickTrackingVersion : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "click_tracking_version",
            table: "redirects",
            type: "TEXT",
            nullable: false,
            defaultValue: Guid.Empty);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE redirects DROP COLUMN click_tracking_version;");
    }
}
