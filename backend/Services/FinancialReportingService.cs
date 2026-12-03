using Backend.Data;
using Backend.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public class FinancialReportingService
{
    private readonly AppDbContext _context;

    private const int RecentTransactionLimit = 5;

    public FinancialReportingService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<BudgetSummaryResponse>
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

    public async Task<EmergencyFundResponse?>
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

    public async Task<List<WishlistResponse>>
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

    public AccountsOverviewResponse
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

    public async Task<DashboardMonthlyGoalsResponse>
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

    public async Task<List<TransactionResponse>>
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

    public async Task<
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
    // ==========================================
// Detailed monthly transaction report
// ==========================================

public async Task<FinancialTransactionReportResponse>
    GetTransactionReport(
        long userId,
        string month,
        CancellationToken cancellationToken)
{
    var transactions = await _context.Transactions
        .AsNoTracking()
        .Where(t =>
            t.UserId == userId &&
            t.Date.StartsWith(month + "-")
        )
        .OrderByDescending(t => t.Date)
        .ThenByDescending(t => t.TransactionId)
        .Select(t => new TransactionResponse
        {
            TransactionId = t.TransactionId,
            UserId = t.UserId,
            Date = t.Date,
            AmountCents = t.AmountCents
        })
        .ToListAsync(cancellationToken);

    long totalAmount = transactions.Sum(
        t => t.AmountCents
    );

    bool hasTransactions = transactions.Count > 0;

    return new FinancialTransactionReportResponse
    {
        Month = month,

        Transactions = transactions,

        TransactionCount = transactions.Count,

        TotalAmountCents = totalAmount,

        AverageAmountCents = hasTransactions
            ? Math.Round(
                (decimal)totalAmount / transactions.Count,
                0,
                MidpointRounding.AwayFromZero
            )
            : null,

        LargestAmountCents = hasTransactions
            ? transactions.Max(t => t.AmountCents)
            : null,

        SmallestAmountCents = hasTransactions
            ? transactions.Min(t => t.AmountCents)
            : null,

        LatestTransaction = transactions.FirstOrDefault(),

        HasTransactions = hasTransactions
    };
}

// ==========================================
// Budget and financial target analysis
// ==========================================

public FinancialBudgetAnalysisResponse BuildBudgetAnalysis(
    BudgetSummaryResponse budget,
    DashboardMonthlyGoalsResponse monthlyGoals)
{
    long income = budget.TotalIncomeCents;

    long expenses = budget.TotalExpensesCents;

    long remaining = income - expenses;

    long targets = monthlyGoals.TotalAmountCents;

    long unallocated = remaining - targets;

    decimal? CalculatePercentage(long amount)
    {
        return income > 0
            ? Math.Round(
                (decimal)amount / income * 100m,
                2
            )
            : null;
    }

    return new FinancialBudgetAnalysisResponse
    {
        TotalIncomeCents = income,

        TotalExpensesCents = expenses,

        RemainingCents = remaining,

        MonthlyTargetsCents = targets,

        UnallocatedBudgetCents = unallocated,

        ExpensePercentage =
            CalculatePercentage(expenses),

        RemainingPercentage =
            CalculatePercentage(remaining),

        TargetPercentage =
            CalculatePercentage(targets),

        UnallocatedPercentage =
            CalculatePercentage(unallocated),

        HasBudget = budget.HasBudget,

        HasDeficit = remaining < 0,

        TargetsExceedBudget =
            targets > 0 &&
            targets > remaining
    };
}

// ==========================================
// Deterministic financial insights
// ==========================================

public List<FinancialInsightResponse> BuildFinancialInsights(
    FinancialBudgetAnalysisResponse budget,
    EmergencyFundResponse? emergencyFund,
    DashboardMonthlyGoalsResponse monthlyGoals,
    FinancialTransactionReportResponse transactions)
{
    var insights = new List<FinancialInsightResponse>();

    void AddInsight(
        string code,
        string severity,
        string title,
        string message)
    {
        insights.Add(new FinancialInsightResponse
        {
            Code = code,
            Severity = severity,
            Title = title,
            Message = message
        });
    }

    // Budget insights.

    if (!budget.HasBudget)
    {
        AddInsight(
            "BUDGET_NOT_CREATED",
            "info",
            "Create a budget",
            "Record recurring income and expenses to begin financial analysis."
        );
    }
    else if (
        budget.TotalIncomeCents == 0 &&
        budget.TotalExpensesCents > 0)
    {
        AddInsight(
            "BUDGET_NO_INCOME",
            "warning",
            "No recurring income",
            "Recurring expenses are recorded without recurring income."
        );
    }
    else if (budget.TotalIncomeCents == 0)
    {
        AddInsight(
            "BUDGET_ZERO_INCOME",
            "info",
            "No positive income recorded",
            "Income allocation percentages are unavailable until positive income is recorded."
        );
    }
    else if (budget.HasDeficit)
    {
        AddInsight(
            "BUDGET_DEFICIT",
            "warning",
            "Budget deficit",
            "Recurring expenses exceed your reported monthly income."
        );
    }
    else if (budget.RemainingCents == 0)
    {
        AddInsight(
            "BUDGET_FULLY_ALLOCATED",
            "warning",
            "Budget fully allocated",
            "Recurring expenses consume all reported monthly income."
        );
    }
    else
    {
        AddInsight(
            "BUDGET_SURPLUS",
            "success",
            "Positive remaining budget",
            "Your reported recurring income exceeds your recurring expenses."
        );
    }

    // Emergency savings insights.

    if (emergencyFund is null)
    {
        AddInsight(
            "EMERGENCY_NOT_CREATED",
            "info",
            "Emergency savings not established",
            "No emergency savings goal has been created."
        );
    }
    else if (emergencyFund.GoalReached)
    {
        AddInsight(
            "EMERGENCY_GOAL_REACHED",
            "success",
            "Emergency savings goal reached",
            "Your recorded emergency savings balance meets or exceeds your goal."
        );
    }
    else
    {
        AddInsight(
            "EMERGENCY_GOAL_PENDING",
            "info",
            "Emergency savings goal in progress",
            "Additional savings are required to reach your recorded emergency savings goal."
        );
    }

    // Monthly financial target insights.

    if (!monthlyGoals.HasGoals)
    {
        AddInsight(
            "MONTHLY_GOALS_EMPTY",
            "info",
            "No monthly financial targets",
            "No monthly financial targets have been recorded."
        );
    }
    else if (
        !budget.HasBudget ||
        budget.TotalIncomeCents <= 0)
    {
        AddInsight(
            "MONTHLY_GOALS_UNASSESSED",
            "info",
            "Financial targets not assessed",
            "A budget with positive recurring income is needed to assess your monthly targets."
        );
    }
    else if (budget.TargetsExceedBudget)
    {
        AddInsight(
            "MONTHLY_GOALS_EXCEED_BUDGET",
            "warning",
            "Financial targets exceed budget",
            "Your monthly financial targets exceed your remaining recurring budget."
        );
    }
    else
    {
        AddInsight(
            "MONTHLY_GOALS_WITHIN_BUDGET",
            "success",
            "Financial targets within budget",
            "Your recorded monthly financial targets fit within your remaining recurring budget."
        );
    }

    // Transaction activity insights.

    if (!transactions.HasTransactions)
    {
        AddInsight(
            "TRANSACTIONS_EMPTY",
            "info",
            "No recorded transactions",
            "No transactions have been recorded for the selected reporting month."
        );
    }

    return insights;
}
}