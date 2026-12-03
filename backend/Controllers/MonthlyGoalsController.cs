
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
[Route("api/monthly-goals")]
public class MonthlyGoalsController : ControllerBase
{
    private readonly AppDbContext _context;

    public MonthlyGoalsController(AppDbContext context)
    {
        _context = context;
    }

    // ==========================================
    // AUTHENTICATION AND OWNERSHIP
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

    private IQueryable<MonthlyGoal> OwnedGoals(
        long userId)
    {
        return _context.MonthlyGoals
            .Where(g => g.UserId == userId);
    }

    private static MonthlyGoalResponse MapGoal(
        MonthlyGoal goal)
    {
        return new MonthlyGoalResponse
        {
            MonthlyGoalId = goal.MonthlyGoalId,
            UserId = goal.UserId,
            AmountCents = goal.AmountCents
        };
    }

    // ==========================================
    // GET ALL MONTHLY GOALS
    // GET: /api/monthly-goals
    // ==========================================

    [HttpGet]
    public async Task<ActionResult<List<MonthlyGoalResponse>>>
        GetMonthlyGoals()
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var goals = await OwnedGoals(userId)
            .AsNoTracking()
            .OrderBy(g => g.MonthlyGoalId)
            .Select(g => new MonthlyGoalResponse
            {
                MonthlyGoalId = g.MonthlyGoalId,
                UserId = g.UserId,
                AmountCents = g.AmountCents
            })
            .ToListAsync();

        return Ok(goals);
    }

    // ==========================================
    // GET INDIVIDUAL MONTHLY GOAL
    // GET: /api/monthly-goals/{monthlyGoalId}
    // ==========================================

    [HttpGet("{monthlyGoalId:long}")]
    public async Task<ActionResult<MonthlyGoalResponse>>
        GetMonthlyGoal(long monthlyGoalId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        var goal = await OwnedGoals(userId)
            .AsNoTracking()
            .SingleOrDefaultAsync(g =>
                g.MonthlyGoalId == monthlyGoalId
            );

        if (goal == null)
        {
            return NotFound(new
            {
                message = "Monthly goal not found."
            });
        }

        return Ok(MapGoal(goal));
    }

    // ==========================================
    // CREATE MONTHLY GOAL
    // POST: /api/monthly-goals
    // ==========================================

    [HttpPost]
    public async Task<ActionResult<MonthlyGoalResponse>>
        CreateMonthlyGoal(MonthlyGoalRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        if (request.AmountCents is null ||
            request.AmountCents <= 0 ||
            request.AmountCents > 100000000000L)
        {
            return BadRequest(new
            {
                message = "Enter a valid monthly goal amount."
            });
        }

        var goal = new MonthlyGoal
        {
            UserId = userId,
            AmountCents = request.AmountCents.Value
        };

        _context.MonthlyGoals.Add(goal);

        await _context.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetMonthlyGoal),
            new
            {
                monthlyGoalId = goal.MonthlyGoalId
            },
            MapGoal(goal)
        );
    }

    // ==========================================
    // UPDATE MONTHLY GOAL
    // PUT: /api/monthly-goals/{monthlyGoalId}
    // ==========================================

    [HttpPut("{monthlyGoalId:long}")]
    public async Task<ActionResult<MonthlyGoalResponse>>
        UpdateMonthlyGoal(
            long monthlyGoalId,
            MonthlyGoalRequest request)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        if (request.AmountCents is null ||
            request.AmountCents <= 0 ||
            request.AmountCents > 100000000000L)
        {
            return BadRequest(new
            {
                message = "Enter a valid monthly goal amount."
            });
        }

        long amountCents = request.AmountCents.Value;

        await using var transaction =
            await _context.Database.BeginTransactionAsync();

        int updated = await OwnedGoals(userId)
            .Where(g =>
                g.MonthlyGoalId == monthlyGoalId
            )
            .ExecuteUpdateAsync(setters =>
                setters.SetProperty(
                    g => g.AmountCents,
                    amountCents
                )
            );

        if (updated == 0)
        {
            return NotFound(new
            {
                message = "Monthly goal not found."
            });
        }

        var goal = await OwnedGoals(userId)
            .AsNoTracking()
            .SingleAsync(g =>
                g.MonthlyGoalId == monthlyGoalId
            );

        await transaction.CommitAsync();

        return Ok(MapGoal(goal));
    }

    // ==========================================
    // DELETE MONTHLY GOAL
    // DELETE: /api/monthly-goals/{monthlyGoalId}
    // ==========================================

    [HttpDelete("{monthlyGoalId:long}")]
    public async Task<IActionResult>
        DeleteMonthlyGoal(long monthlyGoalId)
    {
        if (!TryGetUserId(out long userId) ||
            !await UserExists(userId))
        {
            return Unauthorized();
        }

        int deleted = await OwnedGoals(userId)
            .Where(g =>
                g.MonthlyGoalId == monthlyGoalId
            )
            .ExecuteDeleteAsync();

        if (deleted == 0)
        {
            return NotFound(new
            {
                message = "Monthly goal not found."
            });
        }

        return NoContent();
    }
}
