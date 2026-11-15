namespace Backend.Models;

public class WishlistItem
{
    public long WishlistItemId { get; set; }
    public long WishlistId { get; set; }
    public string Name { get; set; } = "";
    public string Link { get; set; } = "";
}