using JustShortIt.Service;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace JustShortIt.Migrations;

[DbContext(typeof(JustShortItDbContext))]
[Migration("20261130200000_ArchiveOldRedirectClicks")]
public class ArchiveOldRedirectClicks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "archived_click_count",
            table: "redirects",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.CreateIndex(
            name: "IX_redirect_click_events_clicked_at_utc",
            table: "redirect_click_events",
            column: "clicked_at_utc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_redirect_click_events_clicked_at_utc",
            table: "redirect_click_events");
        migrationBuilder.Sql("ALTER TABLE redirects DROP COLUMN archived_click_count;");
    }
}
