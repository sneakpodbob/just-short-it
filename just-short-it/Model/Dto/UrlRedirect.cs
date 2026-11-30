using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace JustShortIt.Model.Dto;

/// <summary>
/// UI model used when creating or displaying a short URL mapping.
/// </summary>
/// <param name="Id">Short identifier for the redirect. Allowed: letters, digits, dot, underscore, dash (1-16 chars).</param>
/// <param name="Target">Absolute HTTP or HTTPS destination URL.</param>
/// <param name="ExpirationDate">
/// Expiration payload serialized as <see cref="long"/> from <see cref="DateTime.ToBinary()"/>.
/// </param>
[BindProperties]
public record UrlRedirect(
	[Required, RegularExpression(RedirectAlias.Pattern, ErrorMessage = "ID must be 1–16 characters using letters, numbers, dots, underscores or dashes.")]
	string Id,
	[Required] string Target,
	[Required] string ExpirationDate);
