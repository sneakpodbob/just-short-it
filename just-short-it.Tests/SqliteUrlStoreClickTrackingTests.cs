using JustShortIt.Model.Database;
using JustShortIt.Pages;
using JustShortIt.Service;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JustShortIt.Tests;

public class SqliteUrlStoreClickTrackingTests
{
    [Test]
    public async Task CreateAsync_OnNewRedirect_SetsCreatedAtUtc()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);

        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var created = await store.CreateAsync("abc", "https://example.test", DateTime.UtcNow.AddMinutes(30));

        await Assert.That(created).IsTrue();

        var redirect = await fixture.DbContext.Redirects.AsNoTracking().SingleAsync(x => x.Id == "abc");
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        await Assert.That(redirect.CreatedAtUtc).IsGreaterThanOrEqualTo(before);
        await Assert.That(redirect.CreatedAtUtc).IsLessThanOrEqualTo(after);
    }

    [Test]
    public async Task CreateAsync_WhenReusingExpiredId_StartsWithFreshHistory()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var oldExpiry = DateTimeOffset.UtcNow.AddDays(-148).ToUnixTimeSeconds();
        var oldCreatedAtUtc = oldExpiry - 86_400;

        var oldRedirect = new StoredUrlRedirect
        {
            Id = "abc",
            Target = "https://old.example",
            ExpiresAtUtc = oldExpiry,
            CreatedAtUtc = oldCreatedAtUtc,
            ArchivedClickCount = 4
        };
        fixture.DbContext.Redirects.Add(oldRedirect);
        fixture.DbContext.BlockedRedirectIds.Add(new BlockedRedirectId
        {
            Id = "abc",
            ExpiresAtUtc = oldExpiry + 12_700_800
        });
        await fixture.DbContext.SaveChangesAsync();

        fixture.DbContext.RedirectClickEvents.Add(new RedirectClickEvent
        {
            RedirectId = "abc",
            ClickedAtUtc = oldExpiry - 60,
            Referrer = "https://old-referrer.example"
        });
        await fixture.DbContext.SaveChangesAsync();

        var queue = new RedirectClickQueue();
        var oldVersion = oldRedirect.ClickTrackingVersion;
        await queue.EnqueueAsync("abc", oldVersion, "https://queued-referrer.example", oldExpiry - 10);
        var store = CreateStore(fixture.DbContext);
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var created = await store.CreateAsync("abc", "https://new.example", DateTime.UtcNow.AddHours(2));

        await Assert.That(created).IsTrue();

        var redirect = await fixture.DbContext.Redirects.AsNoTracking().SingleAsync(x => x.Id == "abc");
        await Assert.That(redirect.CreatedAtUtc).IsGreaterThanOrEqualTo(before);
        await Assert.That(redirect.ClickTrackingVersion).IsNotEqualTo(oldVersion);
        await Assert.That(redirect.Target).IsEqualTo("https://new.example");
        await Assert.That(redirect.ArchivedClickCount).IsEqualTo(0);
        await Assert.That(await store.GetClickCountAsync("abc")).IsEqualTo(0);

        await CreateIndexPage(store, queue, "https://current-referrer.example").OnGetAsync("abc");
        await DrainQueueAsync(fixture, queue);
        var events = await store.GetClickEventsAsync("abc");
        await Assert.That(events.Single().Referrer).IsEqualTo("https://current-referrer.example");
    }

    [Test]
    public async Task ClickRetention_SummarizesOldClicksOnceAndKeepsRecentDetails()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var db = fixture.DbContext;
        var now = new DateTimeOffset(2024, 2, 29, 12, 0, 0, TimeSpan.Zero);
        var cutoff = new DateTimeOffset(2023, 2, 28, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var activeUntil = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
        db.Redirects.AddRange(
            new StoredUrlRedirect
            {
                Id = "mixed", Target = "https://example.test/mixed", CreatedAtUtc = cutoff - 3600,
                ExpiresAtUtc = activeUntil, ArchivedClickCount = 3
            },
            new StoredUrlRedirect
            {
                Id = "archive", Target = "https://example.test/archive", CreatedAtUtc = cutoff - 3600,
                ExpiresAtUtc = activeUntil
            });
        await db.SaveChangesAsync();

        db.RedirectClickEvents.AddRange(
            new RedirectClickEvent { RedirectId = "mixed", ClickedAtUtc = cutoff - 100, Referrer = "https://old.example/path" },
            new RedirectClickEvent { RedirectId = "mixed", ClickedAtUtc = cutoff - 1, Referrer = null },
            new RedirectClickEvent { RedirectId = "mixed", ClickedAtUtc = cutoff, Referrer = "https://retained.example/path?q=1" },
            new RedirectClickEvent { RedirectId = "mixed", ClickedAtUtc = cutoff + 1, Referrer = null },
            new RedirectClickEvent { RedirectId = "archive", ClickedAtUtc = cutoff - 1, Referrer = null });
        await db.SaveChangesAsync();

        var store = CreateStore(db);
        var repository = new SqliteMaintenanceRepository(db, NullLogger<SqliteMaintenanceRepository>.Instance);
        var retention = new ClickRetentionInvocable(repository, new FixedClock(now));

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_click_removal BEFORE DELETE ON redirect_click_events
            BEGIN
                SELECT RAISE(ABORT, 'Test database refuses the delete');
            END;
            """);
        SqliteException? failure = null;
        try
        {
            await retention.Invoke();
        }
        catch (SqliteException ex)
        {
            failure = ex;
        }

        await Assert.That(failure).IsNotNull();
        await Assert.That((await store.GetRedirectAsync("mixed"))!.ArchivedClickCount).IsEqualTo(3);
        await Assert.That(await db.RedirectClickEvents.CountAsync()).IsEqualTo(5);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_click_removal;");

        await retention.Invoke();
        await retention.Invoke();

        var mixed = await store.GetRedirectAsync("mixed");
        await Assert.That(mixed!.ArchivedClickCount).IsEqualTo(5);
        await Assert.That(await store.GetClickCountAsync("mixed")).IsEqualTo(7);
        var recent = await store.GetClickEventsAsync("mixed");
        await Assert.That(recent.Count).IsEqualTo(2);
        await Assert.That(recent[0].ClickedAtUtc).IsEqualTo(cutoff + 1);
        await Assert.That(recent[1].ClickedAtUtc).IsEqualTo(cutoff);
        await Assert.That(recent[1].Referrer).IsEqualTo("https://retained.example/path?q=1");

        await Assert.That(await store.GetClickCountAsync("archive")).IsEqualTo(1);
        await Assert.That((await store.GetClickEventsAsync("archive")).Count).IsEqualTo(0);
        var counts = await store.GetClickCountsForActiveRedirectsAsync();
        await Assert.That(counts["mixed"]).IsEqualTo(7);
        await Assert.That(counts["archive"]).IsEqualTo(1);
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Test]
    public async Task OnGetAsync_RedirectsBeforeWriting_AndShutdownSavesQueuedClicks()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);
        var queue = new RedirectClickQueue();
        const string referrer = "https://ref.example/path?source=newsletter";

        var created = await store.CreateAsync("abc", "https://example.test", DateTime.UtcNow.AddHours(1));
        await Assert.That(created).IsTrue();

        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var withReferrer = await CreateIndexPage(store, queue, referrer).OnGetAsync("abc");
        var withoutReferrer = await CreateIndexPage(store, queue, null).OnGetAsync("abc");
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await Assert.That((withReferrer as RedirectResult)?.Url).IsEqualTo("https://example.test");
        await Assert.That((withoutReferrer as RedirectResult)?.Url).IsEqualTo("https://example.test");
        await Assert.That(await store.GetClickCountAsync("abc")).IsEqualTo(0);

        await DrainQueueAsync(fixture, queue);
        var events = await store.GetClickEventsAsync("abc");

        await Assert.That(events.Count).IsEqualTo(2);
        await Assert.That(events.Count(click => click.Referrer is null)).IsEqualTo(1);
        await Assert.That(events.Count(click => click.Referrer == referrer)).IsEqualTo(1);
        foreach (var click in events)
        {
            await Assert.That(click.ClickedAtUtc).IsGreaterThanOrEqualTo(before);
            await Assert.That(click.ClickedAtUtc).IsLessThanOrEqualTo(after);
        }
    }

    [Test]
    public async Task OnGetAsync_ReturnsTheFriendly404ForUnknownAndExpiredIds()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);
        var queue = new RedirectClickQueue();
        var expiry = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
        fixture.DbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "expired",
            Target = "https://example.test",
            ExpiresAtUtc = expiry,
            CreatedAtUtc = expiry - 60
        });
        await fixture.DbContext.SaveChangesAsync();

        foreach (var id in new[] { "missing", "expired" })
        {
            var index = CreateIndexPage(store, queue, null);
            await Assert.That(await index.OnGetAsync(id) is PageResult).IsTrue();
            await Assert.That(index.Response.StatusCode).IsEqualTo(StatusCodes.Status404NotFound);
            await Assert.That(index.ErrorMessage).IsEqualTo("Redirect ID not found, it may have been deleted or expired");
        }

        var home = CreateIndexPage(store, queue, null);
        await Assert.That(await home.OnGetAsync(null) is PageResult).IsTrue();
        await Assert.That(home.Response.StatusCode).IsEqualTo(StatusCodes.Status200OK);
    }

    [Test]
    public async Task QueuedClick_ForDeletedAndRecreatedId_DoesNotAttachToNewRedirect()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);
        var queue = new RedirectClickQueue();
        var expiresAt = DateTime.UtcNow.AddHours(1);

        await Assert.That(await store.CreateAsync("abc", "https://example.test", expiresAt)).IsTrue();
        await CreateIndexPage(store, queue, "https://old.example").OnGetAsync("abc");
        await store.DeleteAsync("abc");
        var block = await fixture.DbContext.BlockedRedirectIds.SingleAsync(x => x.Id == "abc");
        block.ExpiresAtUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1;
        await fixture.DbContext.SaveChangesAsync();
        await Assert.That(await store.CreateAsync("abc", "https://example.test", expiresAt)).IsTrue();
        await CreateIndexPage(store, queue, "https://new.example").OnGetAsync("abc");

        await DrainQueueAsync(fixture, queue);
        var events = await store.GetClickEventsAsync("abc");

        await Assert.That(events.Count).IsEqualTo(1);
        await Assert.That(events.Single().Referrer).IsEqualTo("https://new.example");
    }

    [Test]
    public async Task GetClickCountsForActiveRedirectsAsync_ExcludesExpiredRedirects()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);

        fixture.DbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "active",
            Target = "https://active.example",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
            CreatedAtUtc = DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeSeconds()
        });

        fixture.DbContext.Redirects.Add(new StoredUrlRedirect
        {
            Id = "expired",
            Target = "https://expired.example",
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds(),
            CreatedAtUtc = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds()
        });

        await fixture.DbContext.SaveChangesAsync();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        fixture.DbContext.RedirectClickEvents.AddRange(
            new RedirectClickEvent { RedirectId = "active", ClickedAtUtc = now - 3, Referrer = null },
            new RedirectClickEvent { RedirectId = "active", ClickedAtUtc = now - 2, Referrer = null },
            new RedirectClickEvent { RedirectId = "expired", ClickedAtUtc = now - 1, Referrer = null });
        await fixture.DbContext.SaveChangesAsync();

        var counts = await store.GetClickCountsForActiveRedirectsAsync();

        await Assert.That(counts.Count).IsEqualTo(1);
        await Assert.That(counts["active"]).IsEqualTo(2);
    }

    [Test]
    public async Task DeleteAsync_RemovesRedirectAndClickEvents()
    {
        await using var fixture = await SqliteFixture.CreateAsync();
        var store = CreateStore(fixture.DbContext);

        var created = await store.CreateAsync("abc", "https://example.test", DateTime.UtcNow.AddHours(1));
        await Assert.That(created).IsTrue();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        fixture.DbContext.RedirectClickEvents.AddRange(
            new RedirectClickEvent { RedirectId = "abc", ClickedAtUtc = now, Referrer = null },
            new RedirectClickEvent { RedirectId = "abc", ClickedAtUtc = now + 1, Referrer = "https://ref.example" });
        await fixture.DbContext.SaveChangesAsync();

        await store.DeleteAsync("abc");

        await Assert.That(await fixture.DbContext.Redirects.AsNoTracking().AnyAsync(x => x.Id == "abc")).IsFalse();
        await Assert.That(await fixture.DbContext.RedirectClickEvents.AsNoTracking().AnyAsync(x => x.RedirectId == "abc")).IsFalse();
    }

    [Test]
    public async Task RemoveExpiredRedirectsAsync_RemovesExpiredRedirectsAndClickEvents()
    {
        await using var fixture = await SqliteFixture.CreateAsync();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        fixture.DbContext.Redirects.AddRange(
            new StoredUrlRedirect
            {
                Id = "active",
                Target = "https://active.example",
                ExpiresAtUtc = now + 600,
                CreatedAtUtc = now - 1200
            },
            new StoredUrlRedirect
            {
                Id = "expired",
                Target = "https://expired.example",
                ExpiresAtUtc = now - 600,
                CreatedAtUtc = now - 7200
            });
        await fixture.DbContext.SaveChangesAsync();

        fixture.DbContext.RedirectClickEvents.AddRange(
            new RedirectClickEvent { RedirectId = "active", ClickedAtUtc = now - 50, Referrer = null },
            new RedirectClickEvent { RedirectId = "expired", ClickedAtUtc = now - 40, Referrer = null });
        fixture.DbContext.BlockedRedirectIds.AddRange(
            new BlockedRedirectId { Id = "expired", ExpiresAtUtc = now - 600 + 12_700_800 },
            new BlockedRedirectId { Id = "released", ExpiresAtUtc = now - 1 });
        await fixture.DbContext.SaveChangesAsync();

        var repository = new SqliteMaintenanceRepository(fixture.DbContext, NullLogger<SqliteMaintenanceRepository>.Instance);
        await repository.RemoveExpiredRedirectsAsync();

        await Assert.That(await fixture.DbContext.Redirects.AsNoTracking().AnyAsync(x => x.Id == "active")).IsTrue();
        await Assert.That(await fixture.DbContext.Redirects.AsNoTracking().AnyAsync(x => x.Id == "expired")).IsFalse();
        await Assert.That(await fixture.DbContext.RedirectClickEvents.AsNoTracking().AnyAsync(x => x.RedirectId == "active")).IsTrue();
        await Assert.That(await fixture.DbContext.RedirectClickEvents.AsNoTracking().AnyAsync(x => x.RedirectId == "expired")).IsFalse();
        var block = await fixture.DbContext.BlockedRedirectIds.AsNoTracking().SingleAsync();
        await Assert.That(block.Id).IsEqualTo("expired");
        await Assert.That(block.ExpiresAtUtc).IsEqualTo(now - 600 + 12_700_800);
    }

    private static SqliteUrlStore CreateStore(JustShortItDbContext dbContext)
    {
        return new SqliteUrlStore(
            dbContext,
            new TestReservedIdProvider([]),
            NullLogger<SqliteUrlStore>.Instance);
    }

    private static IndexModel CreateIndexPage(SqliteUrlStore store, RedirectClickQueue queue, string? referrer)
    {
        var context = new DefaultHttpContext();
        if (referrer is not null)
        {
            context.Request.Headers.Referer = referrer;
        }

        return new IndexModel(store, queue, NullLogger<IndexModel>.Instance)
        {
            PageContext = new PageContext { HttpContext = context }
        };
    }

    private static async Task DrainQueueAsync(SqliteFixture fixture, RedirectClickQueue queue)
    {
        var services = new ServiceCollection();
        services.AddDbContext<JustShortItDbContext>(options => options.UseSqlite(fixture.ConnectionString));
        services.AddScoped(provider => CreateStore(provider.GetRequiredService<JustShortItDbContext>()));

        await using var provider = services.BuildServiceProvider();
        using var worker = new RedirectClickWriter(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<RedirectClickWriter>.Instance);
        using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await worker.StartAsync(CancellationToken.None);
        await worker.StopAsync(shutdown.Token);
    }

    private sealed class TestReservedIdProvider(IEnumerable<string> reservedIds) : IReservedIdProvider
    {
        public IReadOnlySet<string> ReservedIds { get; } = new HashSet<string>(reservedIds, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SqliteFixture : IAsyncDisposable
    {
        private SqliteFixture(SqliteConnection connection, JustShortItDbContext dbContext)
        {
            Connection = connection;
            DbContext = dbContext;
        }

        private SqliteConnection Connection { get; }
        public string ConnectionString => Connection.ConnectionString;
        public JustShortItDbContext DbContext { get; }

        public static async Task<SqliteFixture> CreateAsync()
        {
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = Guid.NewGuid().ToString(),
                Mode = SqliteOpenMode.Memory,
                Cache = SqliteCacheMode.Shared,
                Pooling = false
            }.ToString());
            await connection.OpenAsync();

            var options = new DbContextOptionsBuilder<JustShortItDbContext>()
                .UseSqlite(connection)
                .Options;

            var dbContext = new JustShortItDbContext(options);
            await dbContext.Database.EnsureCreatedAsync();

            return new SqliteFixture(connection, dbContext);
        }

        public async ValueTask DisposeAsync()
        {
            await DbContext.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}
