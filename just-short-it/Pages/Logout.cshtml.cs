using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace JustShortIt.Pages;

public class LogoutModel : PageModel
{
    private readonly ILogger<LogoutModel> _logger;

    public LogoutModel(ILogger<LogoutModel> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Signs the current user out and returns to the landing page.
    /// </summary>
    /// <returns>A redirect to the index page after cookie sign-out.</returns>
    public async Task<IActionResult> OnPostAsync()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (User.Identity?.IsAuthenticated == true)
        {
            _logger.LogInformation("Owner signed out.");
        }

        return RedirectToPage("Index");
    }

    /// <summary>
    /// Prevents state-changing logout via GET requests.
    /// </summary>
    /// <returns>A 405 response.</returns>
    public IActionResult OnGet() => StatusCode(StatusCodes.Status405MethodNotAllowed);
}
