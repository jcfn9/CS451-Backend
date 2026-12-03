
using System.IdentityModel.Tokens.Jwt;
using Backend.Data;
using Backend.DTOs;
using Backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Backend.Controllers;

[ApiController]
[Authorize]
[Route("api/dashboard")]
public class DashboardController : ControllerBase
{
    private readonly AppDbContext _context;

    private readonly FinancialReportingService _reporting;

    public DashboardController(AppDbContext context, FinancialReportingService reporting)
    {
        _context = context;
        _reporting = reporting;
    }

    // ==========================================
    // Authentication helper
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        var subject = User.FindFirst(
            JwtRegisteredClaimNames.Sub
        )?.Value;

        return long.TryParse(subject, out userId)
            && userId > 0;
    }

    // ==========================================
    // GET /api/dashboard
    // ==========================================

    [HttpGet]
    public async Task<ActionResult<DashboardResponse>>
        GetDashboard(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        // Use a read transaction so that all Dashboard
        // sections reflect a consistent database snapshot.

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                cancellationToken
            );

        // Verify the authenticated user still exists.

        var user = await _context.Users
            .AsNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => new DashboardUserResponse
            {
                UserId = u.UserId,
                FirstName = u.FirstName,
                LastName = u.LastName,
                Username = u.Username
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return Unauthorized();
        }

        // Retrieve financial sections sequentially.
        // A single DbContext does not support concurrent
        // database operations.

        var budget = await _reporting.GetBudgetSummary(
            userId,
            cancellationToken
        );

        var emergencyFund = await _reporting.GetEmergencyFund(
            userId,
            cancellationToken
        );

        var wishlists = await _reporting.GetWishlists(
            userId,
            cancellationToken
        );

        var accounts = _reporting.BuildAccountsOverview(
            emergencyFund,
            wishlists
        );

        var monthlyGoals = await _reporting.GetMonthlyGoals(
            userId,
            cancellationToken
        );

        var recentTransactions =
            await _reporting.GetRecentTransactions(
                userId,
                cancellationToken
            );

        var monthlyTotals =
            await _reporting.GetMonthlyTransactionTotals(
                userId,
                cancellationToken
            );

        var response = new DashboardResponse
        {
            User = user,
            Budget = budget,
            Accounts = accounts,
            Wishlists = wishlists,
            MonthlyGoals = monthlyGoals,
            RecentTransactions = recentTransactions,
            MonthlyTotals = monthlyTotals
        };

        await transaction.CommitAsync(
            cancellationToken
        );

        return Ok(response);
    }

    // ==========================================
    // Budget information
    // ==========================================
}