using JustShortIt.Model.Database;
using JustShortIt.Service;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace JustShortIt.Pages;

[Authorize]
public class RedirectsModel : PageModel
{
    public IReadOnlyList<RedirectListItem> Redirects { get; private set; } = [];

    private SqliteUrlStore Db { get; }
    private readonly ShortLinkBuilder _links;

    public RedirectsModel(SqliteUrlStore db, ShortLinkBuilder links)
    {
        Db = db;
        _links = links;
    }

    public async Task OnGetAsync()
    {
        var redirects = await Db.GetAllAsync();
        var clickCounts = await Db.GetClickCountsForActiveRedirectsAsync();

        Redirects = redirects
            .Select(x => new RedirectListItem(x, clickCounts.GetValueOrDefault(x.Id, 0), _links.Build(Request, x.Id)))
            .ToList();
    }

    public async Task<IActionResult> OnPostDeleteAsync(string id)
    {
        await Db.DeleteAsync(id);
        return RedirectToPage();
    }

    public record RedirectListItem(StoredUrlRedirect Redirect, long ClickCount, string RedirectLink);
}
