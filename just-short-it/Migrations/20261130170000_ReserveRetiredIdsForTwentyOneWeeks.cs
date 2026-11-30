using JustShortIt.Service;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace JustShortIt.Migrations;

[DbContext(typeof(JustShortItDbContext))]
[Migration("20261130170000_ReserveRetiredIdsForTwentyOneWeeks")]
public class ReserveRetiredIdsForTwentyOneWeeks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Only redirects still present have an original expiration timestamp.
        migrationBuilder.Sql("""
            INSERT INTO blocked_redirect_ids (id, expires_at_utc)
            SELECT id, expires_at_utc + 12700800
            FROM redirects
            WHERE true
            ON CONFLICT(id) DO UPDATE SET expires_at_utc = excluded.expires_at_utc;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Keep established release dates on rollback as well.
    }
}
