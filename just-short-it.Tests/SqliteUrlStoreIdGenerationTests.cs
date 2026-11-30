using JustShortIt.Model.Database;
using JustShortIt.Service;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace JustShortIt.Tests;

public class SqliteUrlStoreIdGenerationTests
{
    private const string IdAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
    private const long TwentyOneWeeksInSeconds = 12_700_800;
    private static readonly IReservedIdProvider EmptyReservedIdProvider = new TestReservedIdProvider([]);

    /// <summary>
    /// Verifies the generator starts with the shortest possible ID length when no active IDs exist.
    /// </summary>
    [Test]
    public async Task GenerateNewId_OnEmptyStore_ReturnsSingleCharacterId()
    {
        await using var dbContext = CreateDbContext();
        var store = CreateStore(dbContext);

        var id = await store.GenerateNewId();

        await Assert.That(id.Length).IsEqualTo(1);
        await Assert.That(IdAlphabet.Contains(id[0])).IsTrue();
    }

    /// <summary>
    /// Verifies the generator can still resolve the only free one-character ID in a nearly full keyspace.
    /// </summary>
    [Test]
    public async Task GenerateNewId_WhenAllSingleCharacterIdsButOneAreTaken_ReturnsOnlyRemainingId()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var c in IdAlphabet.Where(x => x != 'Z'))
        {
            dbContext.Redirects.Add(new StoredUrlRedirect
            {
                Id = c.ToString(),
                Target = "https://example.test",
                ExpiresAtUtc = now + 3600,
                CreatedAtUtc = now - 60
            });
        }

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext);
        var id = await store.GenerateNewId();

        await Assert.That(id).IsEqualTo("Z");
    }

    /// <summary>
    /// Verifies generation moves to the next length once the complete one-character keyspace is occupied.
    /// </summary>
    [Test]
    public async Task GenerateNewId_WhenSingleCharacterSpaceIsSaturated_UsesNextLength()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var c in IdAlphabet)
        {
            dbContext.Redirects.Add(new StoredUrlRedirect
            {
                Id = c.ToString(),
                Target = "https://example.test",
                ExpiresAtUtc = now + 3600,
                CreatedAtUtc = now - 60
            });
        }

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext);
        var id = await store.GenerateNewId();

        await Assert.That(id.Length).IsEqualTo(2);
        await Assert.That(id.All(c => IdAlphabet.Contains(c))).IsTrue();
    }

    /// <summary>
    /// Verifies expired redirects remain unavailable while their cooldown block is still active.
    /// </summary>
    [Test]
    public async Task GenerateNewId_WhenOnlyBlockedIdRemains_UsesNextLength()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var c in IdAlphabet.Where(x => x != 'Q'))
        {
            dbContext.Redirects.Add(new StoredUrlRedirect
            {
                Id = c.ToString(),
                Target = "https://example.test",
                ExpiresAtUtc = now + 3600,
                CreatedAtUtc = now - 60
            });
        }

        dbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "Q",
            Target = "https://expired.test",
            ExpiresAtUtc = now - 10,
            CreatedAtUtc = now - 7200
        });

        dbContext.BlockedRedirectIds.Add(new BlockedRedirectId
        {
            Id = "Q",
            ExpiresAtUtc = now + 3600
        });

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext);
        var id = await store.GenerateNewId();

        await Assert.That(id.Length).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies IDs become reusable again once the cooldown block has expired.
    /// </summary>
    [Test]
    public async Task GenerateNewId_WhenCooldownExpired_ReusesExpiredId()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var c in IdAlphabet.Where(x => x != 'Q'))
        {
            dbContext.Redirects.Add(new StoredUrlRedirect
            {
                Id = c.ToString(),
                Target = "https://example.test",
                ExpiresAtUtc = now + 3600,
                CreatedAtUtc = now - 60
            });
        }

        dbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "Q",
            Target = "https://expired.test",
            ExpiresAtUtc = now - 10,
            CreatedAtUtc = now - 7200
        });

        dbContext.BlockedRedirectIds.Add(new BlockedRedirectId
        {
            Id = "Q",
            ExpiresAtUtc = now - 1
        });

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext);
        var id = await store.GenerateNewId();

        await Assert.That(id).IsEqualTo("Q");
    }

    /// <summary>
    /// Verifies create requests fail when the redirect is expired but its cooldown block is still active.
    /// </summary>
    [Test]
    public async Task CreateAsync_WhenIdIsBlockedAfterExpiry_ReturnsFalse()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        dbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "abc",
            Target = "https://expired.test",
            ExpiresAtUtc = now - 10,
            CreatedAtUtc = now - 7200
        });

        dbContext.BlockedRedirectIds.Add(new BlockedRedirectId
        {
            Id = "abc",
            ExpiresAtUtc = now + 3600
        });

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext);
        var created = await store.CreateAsync("abc", "https://new.example", DateTime.UtcNow.AddHours(1));

        await Assert.That(created).IsFalse();
    }

    /// <summary>
    /// Verifies reserved route IDs are rejected by CreateAsync.
    /// </summary>
    [Test]
    public async Task CreateAsync_WhenIdIsReserved_ReturnsFalse()
    {
        await using var dbContext = CreateDbContext();
        var store = CreateStore(dbContext, reservedIdProvider: new TestReservedIdProvider(["Login"]));

        var created = await store.CreateAsync("Login", "https://example.test", DateTime.UtcNow.AddHours(1));

        await Assert.That(created).IsFalse();
    }

    /// <summary>
    /// Verifies reserved route IDs are blocked case-insensitively.
    /// </summary>
    [Test]
    public async Task CreateAsync_WhenIdIsReservedCaseVariant_ReturnsFalse()
    {
        await using var dbContext = CreateDbContext();
        var store = CreateStore(dbContext, reservedIdProvider: new TestReservedIdProvider(["Login"]));

        var created = await store.CreateAsync("login", "https://example.test", DateTime.UtcNow.AddHours(1));

        await Assert.That(created).IsFalse();
    }

    /// <summary>
    /// Verifies generation does not return IDs reserved by routing.
    /// </summary>
    [Test]
    public async Task GenerateNewId_WhenOnlyReservedSingleCharacterRemains_UsesNextLength()
    {
        await using var dbContext = CreateDbContext();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        foreach (var c in IdAlphabet.Where(x => x != 'Q'))
        {
            dbContext.Redirects.Add(new StoredUrlRedirect
            {
                Id = c.ToString(),
                Target = "https://example.test",
                ExpiresAtUtc = now + 3600,
                CreatedAtUtc = now - 60
            });
        }

        await dbContext.SaveChangesAsync();

        var store = CreateStore(dbContext, reservedIdProvider: new TestReservedIdProvider(["q"]));
        var id = await store.GenerateNewId();

        await Assert.That(id.Length).IsEqualTo(2);
    }

    /// <summary>
    /// Verifies manual deletion reserves an ID until the cooldown expires.
    /// </summary>
    [Test]
    public async Task DeleteAsync_ReservesIdForTwentyOneWeeks()
    {
        await using var dbContext = CreateDbContext();
        var store = CreateStore(dbContext);
        var expiration = DateTimeOffset.UtcNow.AddDays(30);

        var created = await store.CreateAsync("abc", "https://example.test", expiration.UtcDateTime);
        await Assert.That(created).IsTrue();
        var block = await dbContext.BlockedRedirectIds.SingleAsync(x => x.Id == "abc");
        await Assert.That(block.ExpiresAtUtc).IsEqualTo(expiration.ToUnixTimeSeconds() + TwentyOneWeeksInSeconds);

        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await store.DeleteAsync("abc");
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var blockedUntil = block.ExpiresAtUtc;
        await Assert.That(blockedUntil).IsGreaterThanOrEqualTo(before + TwentyOneWeeksInSeconds);
        await Assert.That(blockedUntil).IsLessThanOrEqualTo(after + TwentyOneWeeksInSeconds);
        await Assert.That(await store.ExistsAsync("abc")).IsFalse();
        await Assert.That(await store.CreateAsync("abc", "https://other.example", expiration.UtcDateTime)).IsFalse();

        await store.DeleteAsync("abc");
        var persistedBlock = await dbContext.BlockedRedirectIds.AsNoTracking().SingleAsync(x => x.Id == "abc");
        await Assert.That(persistedBlock.ExpiresAtUtc).IsEqualTo(blockedUntil);

        block.ExpiresAtUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
        await dbContext.SaveChangesAsync();
        await Assert.That(await store.CreateAsync("abc", "https://other.example", expiration.UtcDateTime)).IsTrue();
    }

    [Test]
    public async Task DeleteAsync_WhenRedirectAlreadyExpired_AnchorsCooldownToNaturalExpiry()
    {
        await using var dbContext = CreateDbContext();
        var expiry = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds();
        dbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "abc",
            Target = "https://example.test",
            ExpiresAtUtc = expiry,
            CreatedAtUtc = expiry - 60
        });
        await dbContext.SaveChangesAsync();

        await CreateStore(dbContext).DeleteAsync("abc");

        var block = await dbContext.BlockedRedirectIds.AsNoTracking().SingleAsync();
        await Assert.That(block.ExpiresAtUtc).IsEqualTo(expiry + TwentyOneWeeksInSeconds);
    }

    private static SqliteUrlStore CreateStore(
        JustShortItDbContext dbContext,
        IReservedIdProvider? reservedIdProvider = null)
    {
        return new SqliteUrlStore(
            dbContext,
            reservedIdProvider ?? EmptyReservedIdProvider,
            NullLogger<SqliteUrlStore>.Instance);
    }

    /// <summary>
    /// Creates an isolated SQLite database for each test.
    /// </summary>
    private static JustShortItDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<JustShortItDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;

        var context = new JustShortItDbContext(options);
        context.Database.OpenConnection();
        context.Database.EnsureCreated();
        return context;
    }

    private sealed class TestReservedIdProvider : IReservedIdProvider
    {
        public TestReservedIdProvider(IEnumerable<string> reservedIds)
        {
            ReservedIds = new HashSet<string>(reservedIds, StringComparer.OrdinalIgnoreCase);
        }

        public IReadOnlySet<string> ReservedIds { get; }
    }
}
