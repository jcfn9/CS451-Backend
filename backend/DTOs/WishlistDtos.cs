
using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

// Used when creating or renaming a wishlist.
public class WishlistRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; set; } = "";
}

// Used when returning a wishlist overview.
public class WishlistResponse
{
    public long WishlistId { get; set; }

    public long UserId { get; set; }

    public string Name { get; set; } = "";

    public int ItemCount { get; set; }

    public string AccountId =>
        $"wishlist-{WishlistId}";
}

// Used when returning a wishlist and its items.
public class WishlistDetailsResponse : WishlistResponse
{
    public List<WishlistItemResponse> Items { get; set; }
        = new();
}
