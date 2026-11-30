using System.Net;
using JustShortIt.Model.Dto;
using JustShortIt.Pages;
using JustShortIt.Service;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using AuthenticationService = JustShortIt.Service.AuthenticationService;

namespace JustShortIt.Tests;

public class LoginTests
{
    private const string Password = "test-password";
    private const string CookieScheme = CookieAuthenticationDefaults.AuthenticationScheme;

    [Test]
    public async Task LoginPost_LimitsSubmissionsPerIpWithoutLimitingGet()
    {
        var clock = new TestClock();
        var limiter = new LoginRateLimiter(clock);
        var authentication = new AuthenticationService(CreateAccount(), string.Empty);
        var address = IPAddress.Parse("192.0.2.10");

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var page = CreateLoginPage(authentication, limiter, address);
            page.UserModel = new User($"unknown-{attempt}", Password);
            await Assert.That(await page.OnPostAsync() is PageResult).IsTrue();
            await Assert.That(page.Response.StatusCode).IsEqualTo(StatusCodes.Status200OK);
        }

        var blocked = CreateLoginPage(authentication, limiter, address.MapToIPv6());
        blocked.UserModel = new User("another-name", Password);
        await blocked.OnPostAsync();
        await Assert.That(blocked.Response.StatusCode).IsEqualTo(StatusCodes.Status429TooManyRequests);
        await Assert.That(blocked.Response.Headers.RetryAfter.ToString()).IsEqualTo("60");

        var get = CreateLoginPage(authentication, limiter, address);
        await Assert.That(get.OnGet() is PageResult).IsTrue();
        await Assert.That(get.Response.StatusCode).IsEqualTo(StatusCodes.Status200OK);

        await Assert.That(limiter.ConsumeAttempt(IPAddress.Parse("192.0.2.11"))).IsNull();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(limiter.ConsumeAttempt(address)).IsNull();
    }

    [Test]
    public async Task LoginLimiter_RetainsActiveWindowsAtCapacityAndReclaimsExpiredEntries()
    {
        var clock = new TestClock();
        var limiter = new LoginRateLimiter(clock);
        for (var index = 0; index < 4096; index++)
        {
            var address = new IPAddress(new byte[] { 10, 0, (byte)(index >> 8), (byte)index });
            await Assert.That(limiter.ConsumeAttempt(address)).IsNull();
        }

        var newAddress = IPAddress.Parse("192.0.2.10");
        await Assert.That(limiter.ConsumeAttempt(newAddress)).IsEqualTo(TimeSpan.FromMinutes(1));
        await Assert.That(limiter.ConsumeAttempt(IPAddress.Parse("10.0.0.1"))).IsNull();

        clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(limiter.ConsumeAttempt(newAddress)).IsNull();
    }

    [Test]
    public async Task LoginLimiter_ConcurrentSubmissionsShareTheSameQuota()
    {
        var limiter = new LoginRateLimiter(new TestClock());
        var accepted = 0;
        Parallel.For(0, 32, _ =>
        {
            if (limiter.ConsumeAttempt(IPAddress.Loopback) is null)
            {
                Interlocked.Increment(ref accepted);
            }
        });

        await Assert.That(accepted).IsEqualTo(5);
    }

    [Test]
    public async Task LoginCookie_ExpiresTwentyFourHoursAfterSignIn()
    {
        var clock = new TestClock();
        await using var services = CreateCookieServices(CreateAccount(), string.Empty, clock, new EphemeralDataProtectionProvider());
        var cookie = await SignInAsync(services, clock);
        var options = services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CookieScheme);
        await Assert.That(options.SlidingExpiration).IsFalse();

        clock.Advance(TimeSpan.FromHours(23));
        var current = await ReadCookieAsync(services, cookie);
        await Assert.That(current.Result.Succeeded).IsTrue();
        await Assert.That(current.Result.Properties!.ExpiresUtc).IsEqualTo(clock.GetUtcNow().AddHours(1));

        clock.Advance(TimeSpan.FromHours(2));
        var expired = await ReadCookieAsync(services, cookie);
        await Assert.That(expired.Result.Succeeded).IsFalse();
    }

    [Test]
    public async Task LoginCookie_ConfigurationChangeRevokesSessionsWithTheSameProtectionKeys()
    {
        var clock = new TestClock();
        var dataProtection = new EphemeralDataProtectionProvider();
        var account = CreateAccount();
        await using var original = CreateCookieServices(account, string.Empty, clock, dataProtection);
        var cookie = await SignInAsync(original, clock);

        await using var unchanged = CreateCookieServices(account, string.Empty, clock, dataProtection);
        var stillCurrent = await ReadCookieAsync(unchanged, cookie);
        await Assert.That(stillCurrent.Result.Succeeded).IsTrue();

        await using var newPassword = CreateCookieServices(CreateAccount("new-password"), string.Empty, clock, dataProtection);
        await using var newVersion = CreateCookieServices(account, "rotated", clock, dataProtection);
        foreach (var services in new[] { newPassword, newVersion })
        {
            var revoked = await ReadCookieAsync(services, cookie);
            await Assert.That(revoked.Result.Succeeded).IsFalse();
            await Assert.That(revoked.ClearedCookie).IsTrue();
        }

        var newCookie = await SignInAsync(newVersion, clock);
        var signedInAgain = await ReadCookieAsync(newVersion, newCookie);
        await Assert.That(signedInAgain.Result.Succeeded).IsTrue();
    }

    private static ConfiguredAccount CreateAccount(string password = Password)
    {
        const string salt = "test-salt";
        return new ConfiguredAccount("owner", BCrypt.Net.BCrypt.HashPassword(password + salt, workFactor: 4), salt);
    }

    private static ServiceProvider CreateCookieServices(
        ConfiguredAccount account,
        string sessionVersion,
        TimeProvider clock,
        IDataProtectionProvider dataProtection)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(dataProtection);
        services.AddSingleton(new AuthenticationService(account, sessionVersion));
        services.AddAuthentication(CookieScheme).AddCookie(options =>
        {
            AuthenticationService.ConfigureCookie(options);
            options.TimeProvider = clock;
        });
        return services.BuildServiceProvider();
    }

    private static async Task<string> SignInAsync(ServiceProvider services, TimeProvider clock)
    {
        await using var scope = services.CreateAsyncScope();
        var page = CreateLoginPage(
            scope.ServiceProvider.GetRequiredService<AuthenticationService>(), new LoginRateLimiter(clock), IPAddress.Loopback);
        page.HttpContext.RequestServices = scope.ServiceProvider;
        page.UserModel = new User("OWNER", Password);
        var result = await page.OnPostAsync();
        await Assert.That((result as RedirectToPageResult)?.PageName).IsEqualTo("Urls");
        return page.Response.Headers.SetCookie.ToString().Split(';', 2)[0];
    }

    private static async Task<(AuthenticateResult Result, bool ClearedCookie)> ReadCookieAsync(ServiceProvider services, string cookie)
    {
        await using var scope = services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Headers.Cookie = cookie;
        var result = await context.AuthenticateAsync(CookieScheme);
        return (result, context.Response.Headers.SetCookie.Count > 0);
    }

    private static LoginModel CreateLoginPage(AuthenticationService authentication, LoginRateLimiter limiter, IPAddress address)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = address;
        return new LoginModel(authentication, limiter, NullLogger<LoginModel>.Instance)
        {
            PageContext = new PageContext { HttpContext = context }
        };
    }

    private sealed class TestClock : TimeProvider
    {
        private TimeSpan _elapsed;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _elapsed.Ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddDays(20000).Add(_elapsed);
        public void Advance(TimeSpan duration) => _elapsed += duration;
    }
}
