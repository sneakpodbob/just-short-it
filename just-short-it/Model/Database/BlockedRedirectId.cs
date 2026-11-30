using System.ComponentModel.DataAnnotations;

namespace JustShortIt.Model.Database;

/// <summary>
/// Persistence model for redirect IDs reserved until their reuse cooldown ends.
/// </summary>
public class BlockedRedirectId
{
    [StringLength(16)]
    [Key]
    public required string Id { get; init; }
    public long ExpiresAtUtc { get; set; }
}
