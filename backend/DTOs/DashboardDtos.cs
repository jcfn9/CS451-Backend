
namespace Backend.DTOs;

// Authenticated user information displayed
// on the Dashboard.
public class DashboardUserResponse
{
    public long UserId { get; set; }

    public string FirstName { get; set; } = "";

    public string LastName { get; set; } = "";

    public string Username { get; set; } = "";
}

// Combined monthly financial targets.
public class DashboardMonthlyGoalsResponse
{
    public List<MonthlyGoalResponse> Goals
    {
        get;
        set;
    } = new();

    public int GoalCount { get; set; }

    public long TotalAmountCents { get; set; }

    public bool HasGoals { get; set; }
}

// Consolidated Dashboard response.
public class DashboardResponse
{
    public DashboardUserResponse User
    {
        get;
        set;
    } = new();

    public BudgetSummaryResponse Budget
    {
        get;
        set;
    } = new();

    public AccountsOverviewResponse Accounts
    {
        get;
        set;
    } = new();

    public List<WishlistResponse> Wishlists
    {
        get;
        set;
    } = new();

    public DashboardMonthlyGoalsResponse MonthlyGoals
    {
        get;
        set;
    } = new();

    public List<TransactionResponse> RecentTransactions
    {
        get;
        set;
    } = new();

    public List<MonthlyTransactionTotalResponse> MonthlyTotals
    {
        get;
        set;
    } = new();
}
