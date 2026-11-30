using JustShortIt.Model;
using JustShortIt.Model.Dto;
using JustShortIt.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace JustShortIt.Pages;

[Authorize]
public class UrlsModel : PageModel
{
    [BindProperty]
    public UrlRedirect? Model { get; set; }
    [BindProperty(Name = "message")]
    public string? Message { get; set; }
    public string? GeneratedLink { get; set; }

    private SqliteUrlStore Db { get; }
    private readonly ShortLinkBuilder _links;
    private readonly TimeProvider _clock;
    private readonly ILogger<UrlsModel> _logger;

    public UrlsModel(SqliteUrlStore db, ShortLinkBuilder links, TimeProvider clock, ILogger<UrlsModel> logger)
    {
        Db = db;
        _links = links;
        _clock = clock;
        _logger = logger;
    }

    /// <summary>
    /// Ensures the bound form model exists with a candidate ID before rendering the page.
    /// </summary>
    /// <remarks>
    /// This preserves an existing user-entered ID when present and only allocates a new ID when the model is missing
    /// or the ID is blank.
    /// </remarks>
    private async Task EnsureFormModelInitializedAsync()
    {
        if (Model is not null && !string.IsNullOrWhiteSpace(Model.Id))
        {
            return;
        }

        Model = new UrlRedirect(await Db.GenerateNewId(), string.Empty, null);
    }

    /// <summary>
    /// Handles inspect requests by validating the submitted short ID and redirecting to the inspect page when found.
    /// </summary>
    /// <returns>
    /// A redirect to the inspect page for an existing ID; otherwise the current page with validation errors.
    /// </returns>
    public async Task<IActionResult> OnPostInspectAsync()
    {
        var id = Request.Form["Inspect_Id"].ToString().Trim();
        if (string.IsNullOrEmpty(id))
        {
            ModelState.AddModelError("Inspect_Id", "ID is a required field");
            await EnsureFormModelInitializedAsync();
            return Page();
        }

        if (!RedirectAlias.HasValidFormat(id))
        {
            ModelState.AddModelError("Inspect_Id", "ID format is invalid.");
            await EnsureFormModelInitializedAsync();
            return Page();
        }

        if (await Db.ExistsAsync(id))
        {
            return RedirectToPage("Inspect", new { Id = id });
        }

        ModelState.AddModelError("Inspect_Id", "ID does not exist");
        await EnsureFormModelInitializedAsync();
        return Page();
    }

    /// <summary>
    /// Creates a new short URL mapping from the posted form values.
    /// </summary>
    /// <returns>
    /// The page with an error message when validation or persistence fails; otherwise the page with a success message
    /// containing the generated link.
    /// </returns>
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || Model is null) return Page();

        var id = Model.Id.Trim();

        if (!RedirectAlias.HasValidFormat(id))
        {
            ModelState.AddModelError("Model.Id", "ID format is invalid.");
            return Page();
        }

        if (RedirectAlias.IsDotSegment(id) || Db.IsReservedId(id))
        {
            ModelState.AddModelError("Model.Id", "This ID is reserved by the application.");
            return Page();
        }

        if (!HttpUrl.TryParse(Model.Target, out _))
        {
            ModelState.AddModelError("Model.Target", "Enter an absolute HTTP or HTTPS URL.");
            return Page();
        }

        var now = _clock.GetUtcNow().UtcDateTime;
        DateTime? expiresAt = Model.Lifetime switch
        {
            RedirectLifetime.OneDay => now.AddDays(1),
            RedirectLifetime.OneWeek => now.AddDays(7),
            RedirectLifetime.FourWeeks => now.AddDays(28),
            RedirectLifetime.OneYear => now.AddYears(1),
            RedirectLifetime.Never => now.AddYears(1000),
            _ => null
        };
        if (expiresAt is null)
        {
            ModelState.AddModelError("Model.Lifetime", "Select an expiration.");
            return Page();
        }

        try
        {
            if (!await Db.CreateAsync(id, Model.Target, expiresAt.Value))
            {
                ModelState.AddModelError("Model.Id", "This ID is already taken.");
                return Page();
            }
        }
        catch (Exception ex) when (ex is SqliteException or DbUpdateException)
        {
            _logger.LogWarning("Could not save redirect ({ExceptionType}).", ex.GetType().Name);
            ModelState.AddModelError(string.Empty, "Could not save this link. Try again.");
            return Page();
        }

        ModelState.Clear();
        Model = null;

        Message = "URL Generated!";
        GeneratedLink = _links.Build(Request, id);
        await EnsureFormModelInitializedAsync();
        return Page();
    }

    /// <summary>
    /// Renders the creation page and optionally displays a status message from a prior action.
    /// </summary>
    /// <param name="message">User-facing status content to pre-populate on the page.</param>
    /// <returns>The page with an initialized form model.</returns>
    public async Task<IActionResult> OnGet(string message)
    {
        Message = message;
        await EnsureFormModelInitializedAsync();
        return Page();
    }

}
