using Microsoft.EntityFrameworkCore;

namespace JustShortIt.Service;

public class SqliteMaintenanceRepository
{
    private readonly JustShortItDbContext _dbContext;
    private readonly ILogger<SqliteMaintenanceRepository> _logger;

    public SqliteMaintenanceRepository(JustShortItDbContext dbContext, ILogger<SqliteMaintenanceRepository> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task RemoveExpiredRedirectsAsync()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var deletedRedirectCount = await _dbContext.Redirects
            .Where(x => x.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync();

        var deletedBlockedIdCount = await _dbContext.BlockedRedirectIds
            .Where(x => x.ExpiresAtUtc <= now)
            .ExecuteDeleteAsync();

        _logger.LogInformation(
            "Expired redirect cleanup removed {DeletedRedirectCount} redirects and {DeletedBlockedIdCount} blocked IDs.",
            deletedRedirectCount,
            deletedBlockedIdCount);
    }

    public async Task CompactAndCompressDatabaseAsync()
    {
        // VACUUM rebuilds the DB file to reclaim free pages and compact storage.
        _logger.LogInformation("Starting SQLite VACUUM maintenance operation.");
        await _dbContext.Database.ExecuteSqlRawAsync("VACUUM;");
        _logger.LogInformation("Completed SQLite VACUUM maintenance operation.");
    }

    public async Task ArchiveClicksBeforeAsync(long cutoffUtc)
    {
        // Commit the count and the removal together so a retry cannot count the same click twice.
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();
        await _dbContext.Database.ExecuteSqlAsync($"""
            UPDATE redirects
            SET archived_click_count = archived_click_count + archived.click_count
            FROM (
                SELECT redirect_id, COUNT(*) AS click_count
                FROM redirect_click_events
                WHERE clicked_at_utc < {cutoffUtc}
                GROUP BY redirect_id
            ) AS archived
            WHERE redirects.id = archived.redirect_id;
            """);

        var archivedClicks = await _dbContext.RedirectClickEvents
            .Where(click => click.ClickedAtUtc < cutoffUtc)
            .ExecuteDeleteAsync();

        await transaction.CommitAsync();
        _logger.LogInformation("Summarized {ClickCount} old click events.", archivedClicks);
    }
}
