using System.Globalization;
using JustShortIt.Model.Dto;
using JustShortIt.Service;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using AuthenticationService = JustShortIt.Service.AuthenticationService;

namespace JustShortIt.Pages;

public class LoginModel(
    AuthenticationService authentication,
    LoginRateLimiter loginRateLimiter,
    ILogger<LoginModel> logger) : PageModel
{
    [BindProperty]
    public User? UserModel { get; set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (loginRateLimiter.ConsumeAttempt(HttpContext.Connection.RemoteIpAddress) is { } retryAfter)
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            ModelState.AddModelError(string.Empty, "Too many login attempts. Try again in a moment.");
            return Page();
        }

        if (!ModelState.IsValid || UserModel is null)
        {
            return Page();
        }

        var principal = authentication.Authenticate(UserModel.Username, UserModel.Password);
        if (principal is null)
        {
            logger.LogWarning("Login failed.");
            ModelState.AddModelError(string.Empty, "Invalid Username or Password");
            return Page();
        }

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true });

        logger.LogInformation("Owner signed in.");
        return RedirectToPage("Urls");
    }

    public IActionResult OnGet() => Page();
}
