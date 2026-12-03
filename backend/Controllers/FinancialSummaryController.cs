using System.Globalization;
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
[Route("api/financial-summary")]
public class FinancialSummaryController : ControllerBase
{
    private readonly AppDbContext _context;

    private readonly FinancialReportingService _reporting;

    public FinancialSummaryController(
        AppDbContext context,
        FinancialReportingService reporting)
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
    // Month validation
    // ==========================================

    private static bool IsValidMonth(string month)
    {
        return month.Length == 7 &&
            DateOnly.TryParseExact(
                month + "-01",
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _
            );
    }

    // ==========================================
    // GET /api/financial-summary
    //
    // Optional:
    // GET /api/financial-summary?month=2026-12
    // ==========================================

    [HttpGet]
    public async Task<ActionResult<FinancialSummaryResponse>>
        GetFinancialSummary(
            [FromQuery] string? month,
            CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        // Reject explicitly supplied invalid months.

        if (
            Request.Query.ContainsKey("month") &&
            (string.IsNullOrEmpty(month) ||
             !IsValidMonth(month)))
        {
            return BadRequest(new
            {
                message =
                    "Month must be a valid calendar month in YYYY-MM format."
            });
        }

        // Default to the current UTC month.

        string selectedMonth = month ??
            DateTime.UtcNow.ToString(
                "yyyy-MM",
                CultureInfo.InvariantCulture
            );

        // Use a consistent database snapshot.

        await using var transaction =
            await _context.Database.BeginTransactionAsync(
                cancellationToken
            );

        // Verify that the authenticated user exists.

        bool userExists = await _context.Users
            .AsNoTracking()
            .AnyAsync(
                u => u.UserId == userId,
                cancellationToken
            );

        if (!userExists)
        {
            return Unauthorized();
        }

        // Retrieve current recurring budget.

        var budget = await _reporting.GetBudgetSummary(
            userId,
            cancellationToken
        );

        // Retrieve current emergency savings.

        var emergencyFund =
            await _reporting.GetEmergencyFund(
                userId,
                cancellationToken
            );

        // Retrieve monthly financial targets.

        var monthlyGoals =
            await _reporting.GetMonthlyGoals(
                userId,
                cancellationToken
            );

        // Retrieve selected month's transactions.

        var transactionReport =
            await _reporting.GetTransactionReport(
                userId,
                selectedMonth,
                cancellationToken
            );

        // Retrieve transaction totals across months.

        var monthlyTotals =
            await _reporting.GetMonthlyTransactionTotals(
                userId,
                cancellationToken
            );

        // Calculate detailed budget analysis.

        var budgetAnalysis =
            _reporting.BuildBudgetAnalysis(
                budget,
                monthlyGoals
            );

        // Generate deterministic financial feedback.

        var insights =
            _reporting.BuildFinancialInsights(
                budgetAnalysis,
                emergencyFund,
                monthlyGoals,
                transactionReport
            );

        // Construct consolidated response.

        var response = new FinancialSummaryResponse
        {
            Month = selectedMonth,

            GeneratedAtUtc = DateTime.UtcNow,

            Budget = budget,

            BudgetAnalysis = budgetAnalysis,

            EmergencyFund = emergencyFund,

            MonthlyGoals = monthlyGoals,

            TransactionReport = transactionReport,

            MonthlyTotals = monthlyTotals,

            Insights = insights
        };

        await transaction.CommitAsync(
            cancellationToken
        );

        return Ok(response);
    }
}