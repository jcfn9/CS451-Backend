
using System.IdentityModel.Tokens.Jwt;
using Backend.Data;
using Backend.DTOs;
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

    private const int RecentTransactionLimit = 5;

    public DashboardController(AppDbContext context)
    {
        _context = context;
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

        var budget = await GetBudgetSummary(
            userId,
            cancellationToken
        );

        var emergencyFund = await GetEmergencyFund(
            userId,
            cancellationToken
        );

        var wishlists = await GetWishlists(
            userId,
            cancellationToken
        );

        var accounts = BuildAccountsOverview(
            emergencyFund,
            wishlists
        );

        var monthlyGoals = await GetMonthlyGoals(
            userId,
            cancellationToken
        );

        var recentTransactions =
            await GetRecentTransactions(
                userId,
                cancellationToken
            );

        var monthlyTotals =
            await GetMonthlyTransactionTotals(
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

    private async Task<BudgetSummaryResponse>
        GetBudgetSummary(
            long userId,
            CancellationToken cancellationToken)
    {
        var income = await _context.UserIncome
            .AsNoTracking()
            .Where(i => i.UserId == userId)
            .OrderBy(i => i.IncomeId)
            .Select(i => new IncomeResponse
            {
                IncomeId = i.IncomeId,
                Name = i.Name,
                AmountMonthlyCents =
                    i.AmountMonthlyCents
            })
            .ToListAsync(cancellationToken);

        var expenses = await _context.UserExpenses
            .AsNoTracking()
            .Where(e => e.UserId == userId)
            .OrderBy(e => e.ExpenseId)
            .Select(e => new ExpenseResponse
            {
                ExpenseId = e.ExpenseId,
                Name = e.Name,
                AmountMonthlyCents =
                    e.AmountMonthlyCents
            })
            .ToListAsync(cancellationToken);

        long totalIncome = income.Sum(
            i => i.AmountMonthlyCents
        );

        long totalExpenses = expenses.Sum(
            e => e.AmountMonthlyCents
        );

        long remaining =
            totalIncome - totalExpenses;

        decimal expensePercentage =
            totalIncome > 0
                ? Math.Round(
                    (decimal)totalExpenses
                        / totalIncome * 100m,
                    2
                )
                : 0m;

        return new BudgetSummaryResponse
        {
            Income = income,

            Expenses = expenses,

            TotalIncomeCents = totalIncome,

            TotalExpensesCents = totalExpenses,

            RemainingCents = remaining,

            ExpensePercentage = expensePercentage,

            HasBudget =
                income.Count > 0 ||
                expenses.Count > 0
        };
    }

    // ==========================================
    // Emergency savings information
    // ==========================================

    private async Task<EmergencyFundResponse?>
        GetEmergencyFund(
            long userId,
            CancellationToken cancellationToken)
    {
        var fund = await _context.EmergencyFunds
            .AsNoTracking()
            .SingleOrDefaultAsync(
                f => f.UserId == userId,
                cancellationToken
            );

        if (fund is null)
        {
            return null;
        }

        long remaining = Math.Max(
            fund.GoalNumberCents - fund.AmountCents,
            0L
        );

        decimal progressPercentage =
            fund.GoalNumberCents > 0
                ? Math.Round(
                    (decimal)fund.AmountCents
                        / fund.GoalNumberCents * 100m,
                    2
                )
                : 0m;

        bool goalReached =
            fund.GoalNumberCents > 0 &&
            fund.AmountCents >= fund.GoalNumberCents;

        return new EmergencyFundResponse
        {
            EmergencyFundId =
                fund.EmergencyFundId,

            UserId = fund.UserId,

            Name = "Emergency Savings",

            AmountCents = fund.AmountCents,

            GoalNumberCents =
                fund.GoalNumberCents,

            RemainingCents = remaining,

            ProgressPercentage =
                progressPercentage,

            GoalReached = goalReached
        };
    }

    // ==========================================
    // Wishlist information
    // ==========================================

    private async Task<List<WishlistResponse>>
        GetWishlists(
            long userId,
            CancellationToken cancellationToken)
    {
        return await _context.Wishlists
            .AsNoTracking()
            .Where(w => w.UserId == userId)
            .OrderBy(w => w.WishlistId)
            .Select(w => new WishlistResponse
            {
                WishlistId = w.WishlistId,

                UserId = w.UserId,

                Name = w.Name,

                ItemCount =
                    _context.WishlistItems.Count(
                        i => i.WishlistId == w.WishlistId
                    )
            })
            .ToListAsync(cancellationToken);
    }

    // ==========================================
    // Accounts overview
    // ==========================================

    private static AccountsOverviewResponse
        BuildAccountsOverview(
            EmergencyFundResponse? emergencyFund,
            List<WishlistResponse> wishlists)
    {
        var accounts = new List<AccountResponse>();

        int accountProgress = emergencyFund is null
            ? 0
            : emergencyFund.GoalReached
                ? 2
                : 1;

        if (emergencyFund is not null)
        {
            accounts.Add(new AccountResponse
            {
                AccountId =
                    $"emergency-{emergencyFund.EmergencyFundId}",

                ResourceId =
                    emergencyFund.EmergencyFundId,

                AccountType = "emergency",

                Name = emergencyFund.Name,

                AmountCents =
                    emergencyFund.AmountCents,

                GoalNumberCents =
                    emergencyFund.GoalNumberCents,

                RemainingCents =
                    emergencyFund.RemainingCents,

                ProgressPercentage =
                    emergencyFund.ProgressPercentage,

                GoalReached =
                    emergencyFund.GoalReached,

                ItemCount = null
            });
        }

        // Existing wishlists remain visible even if
        // the emergency savings goal is no longer met.

        foreach (var wishlist in wishlists)
        {
            accounts.Add(new AccountResponse
            {
                AccountId = wishlist.AccountId,

                ResourceId = wishlist.WishlistId,

                AccountType = "wishlist",

                Name = wishlist.Name,

                ItemCount = wishlist.ItemCount,

                AmountCents = null,

                GoalNumberCents = null,

                RemainingCents = null,

                ProgressPercentage = null,

                GoalReached = null
            });
        }

        return new AccountsOverviewResponse
        {
            AccountProgress = accountProgress,

            HasEmergencyFund =
                emergencyFund is not null,

            AdditionalAccountsUnlocked =
                accountProgress == 2,

            TotalSavingsCents =
                emergencyFund?.AmountCents ?? 0L,

            AccountCount = accounts.Count,

            WishlistCount = wishlists.Count,

            EmergencyFund = emergencyFund,

            Accounts = accounts
        };
    }

    // ==========================================
    // Monthly financial goals
    // ==========================================

    private async Task<DashboardMonthlyGoalsResponse>
        GetMonthlyGoals(
            long userId,
            CancellationToken cancellationToken)
    {
        var goals = await _context.MonthlyGoals
            .AsNoTracking()
            .Where(g => g.UserId == userId)
            .OrderBy(g => g.MonthlyGoalId)
            .Select(g => new MonthlyGoalResponse
            {
                MonthlyGoalId =
                    g.MonthlyGoalId,

                UserId = g.UserId,

                AmountCents = g.AmountCents
            })
            .ToListAsync(cancellationToken);

        return new DashboardMonthlyGoalsResponse
        {
            Goals = goals,

            GoalCount = goals.Count,

            TotalAmountCents = goals.Sum(
                g => g.AmountCents
            ),

            HasGoals = goals.Count > 0
        };
    }

    // ==========================================
    // Recent transactions
    // ==========================================

    private async Task<List<TransactionResponse>>
        GetRecentTransactions(
            long userId,
            CancellationToken cancellationToken)
    {
        return await _context.Transactions
            .AsNoTracking()
            .Where(t => t.UserId == userId)
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.TransactionId)
            .Take(RecentTransactionLimit)
            .Select(t => new TransactionResponse
            {
                TransactionId =
                    t.TransactionId,

                UserId = t.UserId,

                Date = t.Date,

                AmountCents = t.AmountCents
            })
            .ToListAsync(cancellationToken);
    }

    // ==========================================
    // Monthly transaction totals
    // ==========================================

    private async Task<
        List<MonthlyTransactionTotalResponse>>
        GetMonthlyTransactionTotals(
            long userId,
            CancellationToken cancellationToken)
    {
        return await _context.Transactions
            .AsNoTracking()
            .Where(t =>
                t.UserId == userId &&
                t.Date.Length >= 10
            )
            .GroupBy(t => t.Date.Substring(0, 7))
            .Select(group =>
                new MonthlyTransactionTotalResponse
                {
                    Month = group.Key,

                    TransactionCount =
                        group.LongCount(),

                    TotalAmountCents =
                        group.Sum(t => t.AmountCents)
                }
            )
            .OrderBy(total => total.Month)
            .ToListAsync(cancellationToken);
    }
}
