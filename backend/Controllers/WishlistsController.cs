
using System.IdentityModel.Tokens.Jwt;
using Backend.Data;
using Backend.DTOs;
using Backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Backend.Controllers;

[ApiController]
[Authorize]
[Route("api/wishlists")]
public class WishlistsController : ControllerBase
{
    private readonly AppDbContext _context;

    public WishlistsController(AppDbContext context)
    {
        _context = context;
    }

    // ==========================================
    // AUTHENTICATION AND OWNERSHIP HELPERS
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        var claim = User.FindFirst(
            JwtRegisteredClaimNames.Sub
        )?.Value;

        return long.TryParse(claim, out userId)
            && userId > 0;
    }

    private async Task<bool> UserExists(long userId)
    {
        return await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.UserId == userId);
    }

    private IQueryable<Wishlist> OwnedWishlists(
        long userId)
    {
        return _context.Wishlists
            .Where(w => w.UserId == userId);
    }

    private IQueryable<WishlistItem> OwnedItems(
        long userId,
        long wishlistId)
    {
        return _context.WishlistItems
            .Where(i =>
                i.WishlistId == wishlistId &&
                _context.Wishlists.Any(w =>
                    w.WishlistId == i.WishlistId &&
                    w.UserId == userId
                )
            );
    }

    // ==========================================
    // RESPONSE MAPPING
    // ==========================================

    private static WishlistResponse MapWishlist(
        Wishlist wishlist,
        int itemCount)
    {
        return new WishlistResponse
        {
            WishlistId = wishlist.WishlistId,
            UserId = wishlist.UserId,
            Name = wishlist.Name,
            ItemCount = itemCount
        };
    }

    private static WishlistItemResponse MapItem(
        WishlistItem item)
    {
        return new WishlistItemResponse
        {
            WishlistItemId = item.WishlistItemId,
            WishlistId = item.WishlistId,
            Name = item.Name,
            Link = item.Link
        };
    }

    // ==========================================
    // GET ALL WISHLISTS
    // GET: /api/wishlists
    // ==========================================

    [HttpGet]
    public async Task<ActionResult<List<WishlistResponse>>>
        GetWishlists()
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var wishlists = await OwnedWishlists(userId)
            .AsNoTracking()
            .OrderBy(w => w.WishlistId)
            .Select(w => new WishlistResponse
            {
                WishlistId = w.WishlistId,
                UserId = w.UserId,
                Name = w.Name,

                ItemCount = _context.WishlistItems
                    .Count(i =>
                        i.WishlistId == w.WishlistId
                    )
            })
            .ToListAsync();

        return Ok(wishlists);
    }

    // ==========================================
    // GET INDIVIDUAL WISHLIST
    // GET: /api/wishlists/{wishlistId}
    // ==========================================

    [HttpGet("{wishlistId:long}")]
    public async Task<ActionResult<WishlistDetailsResponse>>
        GetWishlist(long wishlistId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var wishlist = await OwnedWishlists(userId)
            .AsNoTracking()
            .SingleOrDefaultAsync(w =>
                w.WishlistId == wishlistId
            );

        if (wishlist == null)
        {
            return NotFound(new
            {
                message = "Wishlist not found."
            });
        }

        var items = await OwnedItems(userId, wishlistId)
            .AsNoTracking()
            .OrderBy(i => i.WishlistItemId)
            .ToListAsync();

        return Ok(new WishlistDetailsResponse
        {
            WishlistId = wishlist.WishlistId,
            UserId = wishlist.UserId,
            Name = wishlist.Name,
            ItemCount = items.Count,

            Items = items
                .Select(MapItem)
                .ToList()
        });
    }

    // ==========================================
    // CREATE WISHLIST
    // POST: /api/wishlists
    // ==========================================

    [HttpPost]
    public async Task<ActionResult<WishlistResponse>>
        CreateWishlist(WishlistRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        string name = request.Name.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest(new
            {
                message = "A wishlist name is required."
            });
        }

        // Keep the eligibility check and creation
        // within the same database transaction.

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        bool eligible = await _context.EmergencyFunds
            .AnyAsync(f =>
                f.UserId == userId &&
                f.GoalNumberCents > 0 &&
                f.AmountCents >= f.GoalNumberCents
            );

        if (!eligible)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new
                {
                    message =
                        "Reach your emergency savings goal " +
                        "before creating a wishlist."
                }
            );
        }

        var wishlist = new Wishlist
        {
            UserId = userId,
            Name = name
        };

        _context.Wishlists.Add(wishlist);

        await _context.SaveChangesAsync();

        await transaction.CommitAsync();

        return CreatedAtAction(
            nameof(GetWishlist),
            new
            {
                wishlistId = wishlist.WishlistId
            },
            MapWishlist(wishlist, 0)
        );
    }

    // ==========================================
    // RENAME WISHLIST
    // PUT: /api/wishlists/{wishlistId}
    // ==========================================

    [HttpPut("{wishlistId:long}")]
    public async Task<ActionResult<WishlistResponse>>
        UpdateWishlist(
            long wishlistId,
            WishlistRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        string name = request.Name.Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            return BadRequest(new
            {
                message = "A wishlist name is required."
            });
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        var wishlist = await OwnedWishlists(userId)
            .SingleOrDefaultAsync(w =>
                w.WishlistId == wishlistId
            );

        if (wishlist == null)
        {
            return NotFound(new
            {
                message = "Wishlist not found."
            });
        }

        wishlist.Name = name;

        await _context.SaveChangesAsync();

        int itemCount = await OwnedItems(
            userId,
            wishlistId
        ).CountAsync();

        await transaction.CommitAsync();

        return Ok(
            MapWishlist(wishlist, itemCount)
        );
    }

    // ==========================================
    // DELETE WISHLIST
    // DELETE: /api/wishlists/{wishlistId}
    // ==========================================

    [HttpDelete("{wishlistId:long}")]
    public async Task<IActionResult>
        DeleteWishlist(long wishlistId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        var wishlist = await OwnedWishlists(userId)
            .SingleOrDefaultAsync(w =>
                w.WishlistId == wishlistId
            );

        if (wishlist == null)
        {
            return NotFound(new
            {
                message = "Wishlist not found."
            });
        }

        // Explicitly delete child records before
        // deleting the parent wishlist.

        await OwnedItems(userId, wishlistId)
            .ExecuteDeleteAsync();

        _context.Wishlists.Remove(wishlist);

        await _context.SaveChangesAsync();

        await transaction.CommitAsync();

        return NoContent();
    }

    // ==========================================
    // GET WISHLIST ITEMS
    // GET: /api/wishlists/{wishlistId}/items
    // ==========================================

    [HttpGet("{wishlistId:long}/items")]
    public async Task<ActionResult<List<WishlistItemResponse>>>
        GetWishlistItems(long wishlistId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        bool wishlistExists = await OwnedWishlists(userId)
            .AnyAsync(w =>
                w.WishlistId == wishlistId
            );

        if (!wishlistExists)
        {
            return NotFound(new
            {
                message = "Wishlist not found."
            });
        }

        var items = await OwnedItems(userId, wishlistId)
            .AsNoTracking()
            .OrderBy(i => i.WishlistItemId)
            .ToListAsync();

        return Ok(
            items.Select(MapItem).ToList()
        );
    }

    // ==========================================
    // ADD WISHLIST ITEM
    // POST: /api/wishlists/{wishlistId}/items
    // ==========================================

    [HttpPost("{wishlistId:long}/items")]
    public async Task<ActionResult<WishlistItemResponse>>
        AddWishlistItem(
            long wishlistId,
            WishlistItemRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        bool wishlistExists = await OwnedWishlists(userId)
            .AnyAsync(w =>
                w.WishlistId == wishlistId
            );

        if (!wishlistExists)
        {
            return NotFound(new
            {
                message = "Wishlist not found."
            });
        }

        var item = new WishlistItem
        {
            WishlistId = wishlistId,
            Name = request.Name.Trim(),
            Link = request.Link.Trim()
        };

        _context.WishlistItems.Add(item);

        await _context.SaveChangesAsync();

        await transaction.CommitAsync();

        return CreatedAtAction(
            nameof(GetWishlistItem),
            new
            {
                wishlistId,
                itemId = item.WishlistItemId
            },
            MapItem(item)
        );
    }

    // ==========================================
    // GET INDIVIDUAL WISHLIST ITEM
    // GET: /api/wishlists/{wishlistId}/items/{itemId}
    // ==========================================

    [HttpGet("{wishlistId:long}/items/{itemId:long}")]
    public async Task<ActionResult<WishlistItemResponse>>
        GetWishlistItem(
            long wishlistId,
            long itemId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var item = await OwnedItems(userId, wishlistId)
            .AsNoTracking()
            .SingleOrDefaultAsync(i =>
                i.WishlistItemId == itemId
            );

        if (item == null)
        {
            return NotFound(new
            {
                message = "Wishlist item not found."
            });
        }

        return Ok(MapItem(item));
    }

    // ==========================================
    // UPDATE WISHLIST ITEM
    // PUT: /api/wishlists/{wishlistId}/items/{itemId}
    // ==========================================

    [HttpPut("{wishlistId:long}/items/{itemId:long}")]
    public async Task<ActionResult<WishlistItemResponse>>
        UpdateWishlistItem(
            long wishlistId,
            long itemId,
            WishlistItemRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        var item = await OwnedItems(userId, wishlistId)
            .SingleOrDefaultAsync(i =>
                i.WishlistItemId == itemId
            );

        if (item == null)
        {
            return NotFound(new
            {
                message = "Wishlist item not found."
            });
        }

        item.Name = request.Name.Trim();
        item.Link = request.Link.Trim();

        await _context.SaveChangesAsync();

        await transaction.CommitAsync();

        return Ok(MapItem(item));
    }

    // ==========================================
    // DELETE WISHLIST ITEM
    // DELETE: /api/wishlists/{wishlistId}/items/{itemId}
    // ==========================================

    [HttpDelete("{wishlistId:long}/items/{itemId:long}")]
    public async Task<IActionResult>
        DeleteWishlistItem(
            long wishlistId,
            long itemId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        int deleted = await OwnedItems(userId, wishlistId)
            .Where(i =>
                i.WishlistItemId == itemId
            )
            .ExecuteDeleteAsync();

        if (deleted == 0)
        {
            return NotFound(new
            {
                message = "Wishlist item not found."
            });
        }

        return NoContent();
    }
}
