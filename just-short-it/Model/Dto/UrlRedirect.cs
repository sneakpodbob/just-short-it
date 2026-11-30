using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace JustShortIt.Model.Dto;

/// <summary>
/// UI model used when creating or displaying a short URL mapping.
/// </summary>
/// <param name="Id">Short identifier for the redirect. Allowed: letters, digits, dot, underscore, dash (1-16 chars).</param>
/// <param name="Target">Absolute HTTP or HTTPS destination URL.</param>
/// <param name="Lifetime">How long the link should remain active from the time it is created.</param>
[BindProperties]
public record UrlRedirect(
	[Required, RegularExpression(RedirectAlias.Pattern, ErrorMessage = "ID must be 1–16 characters using letters, numbers, dots, underscores or dashes.")]
	string Id,
	[Required] string Target,
	[Required(ErrorMessage = "Select an expiration.")] RedirectLifetime? Lifetime);

public enum RedirectLifetime
{
    [Display(Name = "1 Day")]
    OneDay = 1,
    [Display(Name = "1 Week")]
    OneWeek = 2,
    [Display(Name = "4 Weeks")]
    FourWeeks = 3,
    [Display(Name = "1 Year")]
    OneYear = 4,
    Never = 5
}
