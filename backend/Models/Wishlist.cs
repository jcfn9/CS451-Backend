namespace Backend.Models;

public class Wishlist
{
    public long WishlistId { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
}