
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
[Route("api/accounts")]
public class AccountsController : ControllerBase
{
    private readonly AppDbContext _context;

    public AccountsController(AppDbContext context)
    {
        _context = context;
    }

    // Retrieve the authenticated user's ID.
    private bool TryGetUserId(out long userId)
    {
        var claim = User.FindFirst(
            JwtRegisteredClaimNames.Sub
        )?.Value;

        return long.TryParse(claim, out userId)
            && userId > 0;
    }

    // Convert an emergency fund into a response DTO.
    private static EmergencyFundResponse MapEmergencyFund(
        EmergencyFund fund)
    {
        long remainingCents = Math.Max(
            fund.GoalNumberCents - fund.AmountCents,
            0
        );

        decimal progressPercentage =
            fund.GoalNumberCents > 0
                ? Math.Round(
                    (decimal)fund.AmountCents /
                    fund.GoalNumberCents * 100,
                    2
                )
                : 0;

        bool goalReached =
            fund.GoalNumberCents > 0 &&
            fund.AmountCents >= fund.GoalNumberCents;

        return new EmergencyFundResponse
        {
            EmergencyFundId = fund.EmergencyFundId,
            UserId = fund.UserId,
            Name = "Emergency Savings",
            AmountCents = fund.AmountCents,
            GoalNumberCents = fund.GoalNumberCents,
            RemainingCents = remainingCents,
            ProgressPercentage = progressPercentage,
            GoalReached = goalReached
        };
    }

    // Convert an emergency fund into a generic account.
    private static AccountResponse MapEmergencyAccount(
        EmergencyFund fund)
    {
        var response = MapEmergencyFund(fund);

        return new AccountResponse
        {
            AccountId =
                $"emergency-{fund.EmergencyFundId}",

            ResourceId = fund.EmergencyFundId,
            AccountType = "emergency",
            Name = response.Name,

            AmountCents = response.AmountCents,

            GoalNumberCents =
                response.GoalNumberCents,

            RemainingCents =
                response.RemainingCents,

            ProgressPercentage =
                response.ProgressPercentage,

            GoalReached = response.GoalReached,

            ItemCount = null
        };
    }

    // Convert a wishlist into a generic account.
    private static AccountResponse MapWishlistAccount(
        long wishlistId,
        string name,
        int itemCount)
    {
        return new AccountResponse
        {
            AccountId = $"wishlist-{wishlistId}",
            ResourceId = wishlistId,
            AccountType = "wishlist",
            Name = name,

            AmountCents = null,
            GoalNumberCents = null,
            RemainingCents = null,
            ProgressPercentage = null,
            GoalReached = null,

            ItemCount = itemCount
        };
    }

    // GET: /api/accounts
    [HttpGet]
    public async Task<ActionResult<AccountsOverviewResponse>>
        GetAccounts()
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        bool userExists = await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.UserId == userId);

        if (!userExists)
        {
            return Unauthorized();
        }

        // Retrieve the user's emergency savings account.
        var emergencyFund = await _context.EmergencyFunds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                f => f.UserId == userId
            );

        // Retrieve the user's wishlists and item counts.
        var wishlists = await _context.Wishlists
            .AsNoTracking()
            .Where(w => w.UserId == userId)
            .OrderBy(w => w.WishlistId)
            .Select(w => new
            {
                w.WishlistId,
                w.Name,

                ItemCount = _context.WishlistItems
                    .Count(i =>
                        i.WishlistId == w.WishlistId
                    )
            })
            .ToListAsync();

        var accounts = new List<AccountResponse>();

        EmergencyFundResponse? emergencyResponse = null;

        int accountProgress = 0;

        if (emergencyFund != null)
        {
            emergencyResponse =
                MapEmergencyFund(emergencyFund);

            accounts.Add(
                MapEmergencyAccount(emergencyFund)
            );

            accountProgress =
                emergencyResponse.GoalReached ? 2 : 1;
        }

        // Existing wishlists remain accessible even
        // when the emergency savings goal is not met.
        foreach (var wishlist in wishlists)
        {
            accounts.Add(
                MapWishlistAccount(
                    wishlist.WishlistId,
                    wishlist.Name,
                    wishlist.ItemCount
                )
            );
        }

        var response = new AccountsOverviewResponse
        {
            AccountProgress = accountProgress,

            HasEmergencyFund =
                emergencyFund != null,

            AdditionalAccountsUnlocked =
                accountProgress == 2,

            TotalSavingsCents =
                emergencyFund?.AmountCents ?? 0,

            AccountCount = accounts.Count,

            WishlistCount = wishlists.Count,

            EmergencyFund = emergencyResponse,

            Accounts = accounts
        };

        return Ok(response);
    }

    // GET: /api/accounts/{accountId}
    [HttpGet("{accountId}")]
    public async Task<ActionResult<AccountResponse>>
        GetAccount(string accountId)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        bool userExists = await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.UserId == userId);

        if (!userExists)
        {
            return Unauthorized();
        }

        var parts = accountId.Split('-');

        if (parts.Length != 2 ||
            !long.TryParse(parts[1], out long resourceId) ||
            resourceId <= 0)
        {
            return NotFound(new
            {
                message = "Account not found."
            });
        }

        string accountType = parts[0];

        // Retrieve an emergency savings account.
        if (accountType == "emergency")
        {
            var fund = await _context.EmergencyFunds
                .AsNoTracking()
                .SingleOrDefaultAsync(f =>
                    f.EmergencyFundId == resourceId &&
                    f.UserId == userId
                );

            if (fund == null)
            {
                return NotFound(new
                {
                    message = "Account not found."
                });
            }

            return Ok(
                MapEmergencyAccount(fund)
            );
        }

        // Retrieve a wishlist account.
        if (accountType == "wishlist")
        {
            var wishlist = await _context.Wishlists
                .AsNoTracking()
                .Where(w =>
                    w.WishlistId == resourceId &&
                    w.UserId == userId
                )
                .Select(w => new
                {
                    w.WishlistId,
                    w.Name,

                    ItemCount = _context.WishlistItems
                        .Count(i =>
                            i.WishlistId == w.WishlistId
                        )
                })
                .SingleOrDefaultAsync();

            if (wishlist == null)
            {
                return NotFound(new
                {
                    message = "Account not found."
                });
            }

            return Ok(
                MapWishlistAccount(
                    wishlist.WishlistId,
                    wishlist.Name,
                    wishlist.ItemCount
                )
            );
        }

        return NotFound(new
        {
            message = "Account not found."
        });
    }
}
