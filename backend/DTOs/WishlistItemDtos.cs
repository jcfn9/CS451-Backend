
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

// Used when creating or modifying a wishlist item.
public class WishlistItemRequest : IValidatableObject
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = "";

    [Required]
    [StringLength(2048)]
    public string Link { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(
        ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            yield return new ValidationResult(
                "An item name is required.",
                new[] { nameof(Name) }
            );
        }

        string link = Link?.Trim() ?? "";

        bool validLink =
            Uri.TryCreate(
                link,
                UriKind.Absolute,
                out var uri
            )
            && uri != null
            && (
                uri.Scheme == Uri.UriSchemeHttp ||
                uri.Scheme == Uri.UriSchemeHttps
            )
            && !string.IsNullOrWhiteSpace(uri.Host)
            && string.IsNullOrEmpty(uri.UserInfo)
            && Uri.IsWellFormedUriString(
                link,
                UriKind.Absolute
            );

        if (!validLink)
        {
            yield return new ValidationResult(
                "Enter a valid HTTP or HTTPS URL.",
                new[] { nameof(Link) }
            );
        }
    }
}

// Used when returning an existing wishlist item.
public class WishlistItemResponse
{
    public long WishlistItemId { get; set; }

    public long WishlistId { get; set; }

    public string Name { get; set; } = "";

    public string Link { get; set; } = "";
}
