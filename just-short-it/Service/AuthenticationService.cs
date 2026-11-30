using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using JustShortIt.Model.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace JustShortIt.Service;

public sealed class AuthenticationService(ConfiguredAccount account, string sessionVersion)
{
    private const string SessionStampClaim = "jsi:session-stamp";

    private readonly string _sessionStamp = Convert.ToHexString(SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(new[] { account.Username, account.PasswordHash, account.PasswordSalt, sessionVersion })));

    public static void ConfigureCookie(CookieAuthenticationOptions options)
    {
        options.ExpireTimeSpan = TimeSpan.FromHours(24);
        options.SlidingExpiration = false;
        options.AccessDeniedPath = "/Login";
        options.LoginPath = "/Login";
        options.LogoutPath = "/Logout";
        options.Events.OnValidatePrincipal = ValidateSessionAsync;
    }

    public ClaimsPrincipal? Authenticate(string username, string password)
    {
        if (!string.Equals(account.Username, username, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var saltedPassword = string.Concat(password, account.PasswordSalt);
        if (!BCrypt.Net.BCrypt.Verify(saltedPassword, account.PasswordHash))
        {
            return null;
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, account.Username),
                new Claim(ClaimTypes.Role, "Administrator"),
                new Claim(SessionStampClaim, _sessionStamp)
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        return new ClaimsPrincipal(identity);
    }

    private static async Task ValidateSessionAsync(CookieValidatePrincipalContext context)
    {
        var authentication = context.HttpContext.RequestServices.GetRequiredService<AuthenticationService>();
        if (context.Principal?.FindFirstValue(SessionStampClaim) == authentication._sessionStamp)
        {
            return;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}
