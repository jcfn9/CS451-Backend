
using System.IdentityModel.Tokens.Jwt;
using Backend.Data;
using Backend.DTOs;
using Backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Backend.Controllers;

[ApiController]
[Authorize]
[Route("api/emergency-fund")]
public class EmergencyFundController : ControllerBase
{
    private readonly AppDbContext _context;

    private const long MaxAmountCents = 100000000000L;

    public EmergencyFundController(AppDbContext context)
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

    // Confirm that the authenticated user still exists.
    private async Task<bool> UserExists(long userId)
    {
        return await _context.Users
            .AsNoTracking()
            .AnyAsync(u => u.UserId == userId);
    }

    // Retrieve only the authenticated user's fund.
    private async Task<EmergencyFund?> FindFund(long userId)
    {
        return await _context.EmergencyFunds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                f => f.UserId == userId
            );
    }

    // Calculate the emergency fund response.
    private static EmergencyFundResponse MapFund(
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

            GoalNumberCents =
                fund.GoalNumberCents,

            RemainingCents = remainingCents,

            ProgressPercentage =
                progressPercentage,

            GoalReached = goalReached
        };
    }

    // GET: /api/emergency-fund
    [HttpGet]
    public async Task<ActionResult<EmergencyFundResponse>>
        GetEmergencyFund()
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var fund = await FindFund(userId);

        if (fund == null)
        {
            return NotFound(new
            {
                message = "Emergency fund not found."
            });
        }

        return Ok(MapFund(fund));
    }

    // POST: /api/emergency-fund
    [HttpPost]
    public async Task<ActionResult<EmergencyFundResponse>>
        CreateEmergencyFund(
            CreateEmergencyFundRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        bool fundExists = await _context.EmergencyFunds
            .AnyAsync(f => f.UserId == userId);

        if (fundExists)
        {
            return Conflict(new
            {
                message =
                    "An emergency fund already exists."
            });
        }

        var fund = new EmergencyFund
        {
            UserId = userId,

            AmountCents = request.AmountCents,

            GoalNumberCents =
                request.GoalNumberCents!.Value
        };

        _context.EmergencyFunds.Add(fund);

        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex)
            when (
                ex.InnerException is SqliteException sqlite &&
                sqlite.SqliteExtendedErrorCode == 2067
            )
        {
            // Handles concurrent creation attempts.
            return Conflict(new
            {
                message =
                    "An emergency fund already exists."
            });
        }

        return CreatedAtAction(
            nameof(GetEmergencyFund),
            MapFund(fund)
        );
    }

    // PUT: /api/emergency-fund/goal
    [HttpPut("goal")]
    public async Task<ActionResult<EmergencyFundResponse>>
        UpdateGoal(
            UpdateEmergencyFundGoalRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        long newGoal = request.GoalNumberCents!.Value;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        int affectedRows = await _context.EmergencyFunds
            .Where(f => f.UserId == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    f => f.GoalNumberCents,
                    newGoal
                )
            );

        if (affectedRows == 0)
        {
            return NotFound(new
            {
                message = "Emergency fund not found."
            });
        }

        var fund = await FindFund(userId);

        if (fund == null)
        {
            return NotFound(new
            {
                message = "Emergency fund not found."
            });
        }

        await transaction.CommitAsync();

        return Ok(MapFund(fund));
    }

    // POST: /api/emergency-fund/deposit
    [HttpPost("deposit")]
    public async Task<ActionResult<EmergencyFundResponse>>
        Deposit(EmergencyFundAmountRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        long depositAmount = request.AmountCents!.Value;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        // Perform an atomic balance adjustment.
        // The predicate prevents exceeding the limit.
        int affectedRows = await _context.EmergencyFunds
            .Where(f =>
                f.UserId == userId &&
                f.AmountCents <=
                    MaxAmountCents - depositAmount
            )
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    f => f.AmountCents,
                    f => f.AmountCents + depositAmount
                )
            );

        if (affectedRows == 0)
        {
            var existingFund = await FindFund(userId);

            if (existingFund == null)
            {
                return NotFound(new
                {
                    message = "Emergency fund not found."
                });
            }

            return BadRequest(new
            {
                message =
                    "Deposit exceeds the maximum allowed balance."
            });
        }

        var fund = await FindFund(userId);

        if (fund == null)
        {
            return NotFound(new
            {
                message = "Emergency fund not found."
            });
        }

        await transaction.CommitAsync();

        return Ok(MapFund(fund));
    }

    // POST: /api/emergency-fund/withdraw
    [HttpPost("withdraw")]
    public async Task<ActionResult<EmergencyFundResponse>>
        Withdraw(EmergencyFundAmountRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        long withdrawalAmount =
            request.AmountCents!.Value;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        // Perform an atomic balance adjustment.
        // The predicate prevents a negative balance.
        int affectedRows = await _context.EmergencyFunds
            .Where(f =>
                f.UserId == userId &&
                f.AmountCents >= withdrawalAmount
            )
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(
                    f => f.AmountCents,
                    f => f.AmountCents - withdrawalAmount
                )
            );

        if (affectedRows == 0)
        {
            var existingFund = await FindFund(userId);

            if (existingFund == null)
            {
                return NotFound(new
                {
                    message = "Emergency fund not found."
                });
            }

            return BadRequest(new
            {
                message =
                    "Insufficient emergency savings balance."
            });
        }

        var fund = await FindFund(userId);

        if (fund == null)
        {
            return NotFound(new
            {
                message = "Emergency fund not found."
            });
        }

        await transaction.CommitAsync();

        return Ok(MapFund(fund));
    }
}
