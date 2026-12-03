namespace Backend.DTOs;

// Current recurring budget analysis.
public class FinancialBudgetAnalysisResponse
{
    public long TotalIncomeCents { get; set; }

    public long TotalExpensesCents { get; set; }

    public long RemainingCents { get; set; }

    public long MonthlyTargetsCents { get; set; }

    public long UnallocatedBudgetCents { get; set; }

    public decimal? ExpensePercentage { get; set; }

    public decimal? RemainingPercentage { get; set; }

    public decimal? TargetPercentage { get; set; }

    public decimal? UnallocatedPercentage { get; set; }

    public bool HasBudget { get; set; }

    public bool HasDeficit { get; set; }

    public bool TargetsExceedBudget { get; set; }
}

// Transaction statistics for the selected month.
public class FinancialTransactionReportResponse
{
    public string Month { get; set; } = "";

    public long TransactionCount { get; set; }

    public long TotalAmountCents { get; set; }

    public decimal? AverageAmountCents { get; set; }

    public long? LargestAmountCents { get; set; }

    public long? SmallestAmountCents { get; set; }

    public bool HasTransactions { get; set; }

    public TransactionResponse? LatestTransaction
    {
        get;
        set;
    }

    public List<TransactionResponse> Transactions
    {
        get;
        set;
    } = new();
}

// Deterministic financial feedback.
public class FinancialInsightResponse
{
    public string Code { get; set; } = "";

    public string Severity { get; set; } = "";

    public string Title { get; set; } = "";

    public string Message { get; set; } = "";
}

// Consolidated financial report.
public class FinancialSummaryResponse
{
    public string Month { get; set; } = "";

    public DateTime GeneratedAtUtc { get; set; }

    public BudgetSummaryResponse Budget
    {
        get;
        set;
    } = new();

    public FinancialBudgetAnalysisResponse BudgetAnalysis
    {
        get;
        set;
    } = new();

    public EmergencyFundResponse? EmergencyFund
    {
        get;
        set;
    }

    public DashboardMonthlyGoalsResponse MonthlyGoals
    {
        get;
        set;
    } = new();

    public FinancialTransactionReportResponse TransactionReport
    {
        get;
        set;
    } = new();

    public List<MonthlyTransactionTotalResponse> MonthlyTotals
    {
        get;
        set;
    } = new();

    public List<FinancialInsightResponse> Insights
    {
        get;
        set;
    } = new();
}