
namespace Backend.DTOs;

public class BudgetSummaryResponse
{
    public List<IncomeResponse> Income { get; set; } = new();

    public List<ExpenseResponse> Expenses { get; set; } = new();

    public long TotalIncomeCents { get; set; }

    public long TotalExpensesCents { get; set; }

    public long RemainingCents { get; set; }

    public decimal ExpensePercentage { get; set; }

    public bool HasBudget { get; set; }
}
