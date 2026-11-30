using System.Threading.Channels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using JustShortIt.Service;

namespace JustShortIt.Pages;

public class IndexModel : PageModel
{
    private SqliteUrlStore Db { get; set; }
    private readonly RedirectClickQueue _clickQueue;
    private readonly ILogger<IndexModel> _logger;

    // Bound property
    public string? Id { get; set; }
    public string? ErrorMessage { get; set; }

    /// <summary>
    /// Creates the landing page model that resolves incoming short IDs.
    /// </summary>
    /// <param name="db">Redirect store used to resolve short IDs to target URLs.</param>
    /// <param name="clickQueue">Queue for recording clicks in the background.</param>
    /// <param name="logger">Logger used to record redirect hits and misses.</param>
    public IndexModel(SqliteUrlStore db, RedirectClickQueue clickQueue, ILogger<IndexModel> logger)
    {
        Db = db;
        _clickQueue = clickQueue;
        _logger = logger;
    }

    /// <summary>
    /// Handles landing-page requests and redirects when a valid short ID is provided.
    /// </summary>
    /// <param name="id">Optional short ID from the route or query string.</param>
    /// <returns>
    /// A redirect to the destination URL when found; otherwise the page with an error message when an ID is unknown.
    /// </returns>
    public async Task<IActionResult> OnGetAsync(string? id)
    {
        Id = id;

        if (Id is null) return Page();

        var data = await Db.GetActiveRedirectAsync(Id);
        if (data is not null)
        {
            var clickedAtUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var referrer = string.IsNullOrWhiteSpace(Request.Headers.Referer) ? null : Request.Headers.Referer.ToString();

            try
            {
                await _clickQueue.EnqueueAsync(Id, data.ClickTrackingVersion, referrer, clickedAtUtc, HttpContext.RequestAborted);
            }
            catch (ChannelClosedException)
            {
                _logger.LogWarning("Click queue is closed during shutdown. Redirecting without recording a click.");
            }

            _logger.LogInformation("Redirect hit for ID {RedirectId}.", Id);
            return Redirect(data.Target);
        }

        _logger.LogWarning("Redirect miss for ID {RedirectId}.", Id);

        ErrorMessage = "Redirect ID not found, it may have been deleted or expired";

        return Page();
    }
}
