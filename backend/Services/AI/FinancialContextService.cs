using System.Globalization;
using System.Text;

namespace Backend.Services.AI;

// ==========================================
// What the model is allowed to see
// ==========================================
//
// Everything here is computed in C# (mostly by the existing
// FinancialReportingService) so the model explains numbers rather than
// inventing them. Amounts are dollars rounded to cents. Internal ids,
// emails and wishlist links are left out on purpose (data minimization).

public record MoneyLine(string Name, decimal Amount);

public record ExpenseShare(string Name, decimal Amount, decimal? PercentOfIncome, decimal PercentOfExpenses);

public record InsightContext(string Severity, string Title, string Message);

public record BudgetStatusContext(
    bool HasBudget,
    List<MoneyLine> Income,
    List<MoneyLine> Expenses,
    decimal TotalMonthlyIncome,
    decimal TotalMonthlyExpenses,
    decimal RemainingPerMonth,
    decimal? ExpensePercentOfIncome,
    decimal MonthlySavingsTargets,
    decimal UnallocatedAfterTargets,
    bool HasDeficit,
    bool TargetsExceedBudget);

public record RecurringExpensesContext(
    List<ExpenseShare> Expenses,
    decimal TotalMonthlyExpenses,
    decimal TotalMonthlyIncome,
    string? LargestExpense);

public record EmergencyFundContext(
    decimal Balance,
    decimal Goal,
    decimal Remaining,
    decimal ProgressPercent,
    bool GoalReached);

public record WishlistContext(string Name, int ItemCount);

public record SavingsGoalsContext(
    EmergencyFundContext? EmergencyFund,
    List<decimal> MonthlySavingsTargets,
    decimal TotalMonthlySavingsTargets,
    List<WishlistContext> Wishlists,
    bool WishlistsUnlocked,
    string Note);

public record TransactionLine(string Date, decimal Amount);

public record TransactionHistoryContext(
    string Month,
    int TransactionCount,
    decimal Total,
    decimal? Average,
    decimal? Largest,
    decimal? Smallest,
    List<TransactionLine> Transactions,
    bool Truncated,
    string Note);

public record MonthActivity(string Month, int TransactionCount, decimal Total);

public record MonthComparisonContext(
    MonthActivity First,
    MonthActivity Second,
    decimal Difference,
    decimal? PercentChange,
    string Note);

public record FinancialSummaryContext(
    string Month,
    BudgetStatusContext Budget,
    EmergencyFundContext? EmergencyFund,
    int MonthlySavingsTargetCount,
    int WishlistCount,
    MonthActivity SelectedMonthActivity,
    List<MonthActivity> RecentMonths,
    List<InsightContext> Insights);

public interface IFinancialContextService
{
    Task<FinancialSummaryContext> GetFinancialSummaryAsync(long userId, string? month, CancellationToken cancellationToken);

    Task<BudgetStatusContext> GetBudgetStatusAsync(long userId, CancellationToken cancellationToken);

    Task<RecurringExpensesContext> GetRecurringExpensesAsync(long userId, CancellationToken cancellationToken);

    Task<SavingsGoalsContext> GetSavingsGoalsAsync(long userId, CancellationToken cancellationToken);

    Task<TransactionHistoryContext> GetTransactionHistoryAsync(long userId, string month, int limit, CancellationToken cancellationToken);

    Task<MonthComparisonContext> CompareMonthlyActivityAsync(long userId, string firstMonth, string secondMonth, CancellationToken cancellationToken);
}

public class FinancialContextService : IFinancialContextService
{
    public const int MaxTransactions = 50;

    private readonly FinancialReportingService _reporting;

    public FinancialContextService(FinancialReportingService reporting)
    {
        _reporting = reporting;
    }

    public async Task<FinancialSummaryContext> GetFinancialSummaryAsync(
        long userId,
        string? month,
        CancellationToken cancellationToken)
    {
        string selectedMonth = month ?? CurrentMonth();

        var budget = await _reporting.GetBudgetSummary(userId, cancellationToken);
        var goals = await _reporting.GetMonthlyGoals(userId, cancellationToken);
        var fund = await _reporting.GetEmergencyFund(userId, cancellationToken);
        var wishlists = await _reporting.GetWishlists(userId, cancellationToken);
        var report = await _reporting.GetTransactionReport(userId, selectedMonth, cancellationToken);
        var totals = await _reporting.GetMonthlyTransactionTotals(userId, cancellationToken);

        var analysis = _reporting.BuildBudgetAnalysis(budget, goals);
        var insights = _reporting.BuildFinancialInsights(analysis, fund, goals, report);

        return new FinancialSummaryContext(
            selectedMonth,
            await GetBudgetStatusAsync(userId, cancellationToken),
            MapFund(fund),
            goals.GoalCount,
            wishlists.Count,
            new MonthActivity(selectedMonth, (int)report.TransactionCount, Dollars(report.TotalAmountCents)),
            totals.TakeLast(6)
                .Select(t => new MonthActivity(t.Month, (int)t.TransactionCount, Dollars(t.TotalAmountCents)))
                .ToList(),
            insights.Select(i => new InsightContext(i.Severity, i.Title, i.Message)).ToList());
    }

    public async Task<BudgetStatusContext> GetBudgetStatusAsync(long userId, CancellationToken cancellationToken)
    {
        var budget = await _reporting.GetBudgetSummary(userId, cancellationToken);
        var goals = await _reporting.GetMonthlyGoals(userId, cancellationToken);
        var analysis = _reporting.BuildBudgetAnalysis(budget, goals);

        return new BudgetStatusContext(
            budget.HasBudget,
            budget.Income.Select(i => new MoneyLine(CleanText(i.Name), Dollars(i.AmountMonthlyCents))).ToList(),
            budget.Expenses.Select(e => new MoneyLine(CleanText(e.Name), Dollars(e.AmountMonthlyCents))).ToList(),
            Dollars(analysis.TotalIncomeCents),
            Dollars(analysis.TotalExpensesCents),
            Dollars(analysis.RemainingCents),
            analysis.ExpensePercentage,
            Dollars(analysis.MonthlyTargetsCents),
            Dollars(analysis.UnallocatedBudgetCents),
            analysis.HasDeficit,
            analysis.TargetsExceedBudget);
    }

    public async Task<RecurringExpensesContext> GetRecurringExpensesAsync(long userId, CancellationToken cancellationToken)
    {
        var budget = await _reporting.GetBudgetSummary(userId, cancellationToken);

        long income = budget.TotalIncomeCents;
        long expenses = budget.TotalExpensesCents;

        var shares = budget.Expenses
            .OrderByDescending(e => e.AmountMonthlyCents)
            .Select(e => new ExpenseShare(
                CleanText(e.Name),
                Dollars(e.AmountMonthlyCents),
                income > 0 ? Percent(e.AmountMonthlyCents, income) : null,
                expenses > 0 ? Percent(e.AmountMonthlyCents, expenses) : 0m))
            .ToList();

        return new RecurringExpensesContext(
            shares,
            Dollars(expenses),
            Dollars(income),
            shares.FirstOrDefault()?.Name);
    }

    public async Task<SavingsGoalsContext> GetSavingsGoalsAsync(long userId, CancellationToken cancellationToken)
    {
        var fund = await _reporting.GetEmergencyFund(userId, cancellationToken);
        var goals = await _reporting.GetMonthlyGoals(userId, cancellationToken);
        var wishlists = await _reporting.GetWishlists(userId, cancellationToken);

        return new SavingsGoalsContext(
            MapFund(fund),
            goals.Goals.Select(g => Dollars(g.AmountCents)).ToList(),
            Dollars(goals.TotalAmountCents),
            wishlists.Select(w => new WishlistContext(CleanText(w.Name), w.ItemCount)).ToList(),
            fund?.GoalReached == true,
            "Wishlists unlock once the emergency savings goal is reached. " +
            "Monthly savings targets are amounts only; they have no names or deadlines.");
    }

    public async Task<TransactionHistoryContext> GetTransactionHistoryAsync(
        long userId,
        string month,
        int limit,
        CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, MaxTransactions);

        var report = await _reporting.GetTransactionReport(userId, month, cancellationToken);

        return new TransactionHistoryContext(
            month,
            (int)report.TransactionCount,
            Dollars(report.TotalAmountCents),
            report.AverageAmountCents is { } avg ? Math.Round(avg / 100m, 2) : null,
            report.LargestAmountCents is { } max ? Dollars(max) : null,
            report.SmallestAmountCents is { } min ? Dollars(min) : null,
            report.Transactions.Take(limit).Select(t => new TransactionLine(t.Date, Dollars(t.AmountCents))).ToList(),
            report.Transactions.Count > limit,
            "Transactions record a date and a positive amount only; they have no description or category.");
    }

    public async Task<MonthComparisonContext> CompareMonthlyActivityAsync(
        long userId,
        string firstMonth,
        string secondMonth,
        CancellationToken cancellationToken)
    {
        var totals = await _reporting.GetMonthlyTransactionTotals(userId, cancellationToken);

        MonthActivity Find(string month)
        {
            var total = totals.FirstOrDefault(t => t.Month == month);
            return new MonthActivity(month, (int)(total?.TransactionCount ?? 0), Dollars(total?.TotalAmountCents ?? 0));
        }

        var first = Find(firstMonth);
        var second = Find(secondMonth);

        return new MonthComparisonContext(
            first,
            second,
            second.Total - first.Total,
            first.Total != 0 ? Math.Round((second.Total - first.Total) / first.Total * 100m, 1) : null,
            "Totals are the sum of recorded transactions in each month. Transactions have no categories, " +
            "so this cannot say what the money was spent on.");
    }

    // ==========================================
    // Helpers
    // ==========================================

    private static EmergencyFundContext? MapFund(DTOs.EmergencyFundResponse? fund) =>
        fund is null
            ? null
            : new EmergencyFundContext(
                Dollars(fund.AmountCents),
                Dollars(fund.GoalNumberCents),
                Dollars(fund.RemainingCents),
                fund.ProgressPercentage,
                fund.GoalReached);

    public static decimal Dollars(long cents) => Math.Round(cents / 100m, 2);

    public static string FormatDollars(long cents) =>
        "$" + Dollars(cents).ToString("N2", CultureInfo.InvariantCulture);

    private static decimal Percent(long part, long whole) => Math.Round((decimal)part / whole * 100m, 1);

    public static string CurrentMonth() => DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    // Names typed by users are untrusted: cap the length and strip control
    // characters so they can't smuggle formatting or long instructions.
    public static string CleanText(string value, int maxLength = 60)
    {
        var builder = new StringBuilder(Math.Min(value.Length, maxLength));

        foreach (char c in value.Trim())
        {
            if (builder.Length >= maxLength)
            {
                break;
            }

            builder.Append(char.IsControl(c) ? ' ' : c);
        }

        return builder.ToString();
    }
}
