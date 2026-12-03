namespace Backend.Services.AI;

// What the website can actually do, so the assistant can explain features
// and point users to the right page. Only list things that exist: add an
// entry here when a feature ships, and remove it if one is taken away.
public record AiCapability(
    string Name,
    string Description,
    string? Page,
    bool ReadOnly,
    bool RequiresConfirmation,
    string? Tool,
    bool AvailableInChat);

public interface IAiCapabilityRegistry
{
    IReadOnlyList<AiCapability> GetAll();
}

public class AiCapabilityRegistry : IAiCapabilityRegistry
{
    private static readonly List<AiCapability> Capabilities = new()
    {
        // ---- Website pages ----
        new("View dashboard",
            "See budget totals, emergency savings progress, accounts, wishlists, monthly goals, recent transactions and a monthly chart.",
            "/dashboard", ReadOnly: true, RequiresConfirmation: false, Tool: "get_financial_summary", AvailableInChat: true),

        new("Manage budget",
            "Record recurring monthly income and expenses (for example rent, groceries, utilities) and see what is left each month.",
            "/budget", ReadOnly: false, RequiresConfirmation: false, Tool: "get_budget_status", AvailableInChat: false),

        new("Review recurring expenses",
            "See each recurring monthly expense and its share of income.",
            "/budget", ReadOnly: true, RequiresConfirmation: false, Tool: "get_recurring_expenses", AvailableInChat: true),

        new("Emergency savings account",
            "Create an emergency savings goal, deposit or withdraw money, and raise the goal once it is reached.",
            "/accounts", ReadOnly: false, RequiresConfirmation: false, Tool: "get_savings_goals", AvailableInChat: false),

        new("Wishlists",
            "After reaching the emergency savings goal, create wishlists and add items with links to them.",
            "/accounts", ReadOnly: false, RequiresConfirmation: false, Tool: null, AvailableInChat: false),

        new("Financial summary and transactions",
            "Pick a month to review its transactions, add, edit or delete transactions, and read budget insights.",
            "/financial-summary", ReadOnly: false, RequiresConfirmation: false, Tool: "get_transaction_history", AvailableInChat: false),

        new("Compare months",
            "Compare the total of recorded transactions between two months.",
            "/financial-summary", ReadOnly: true, RequiresConfirmation: false, Tool: "compare_monthly_activity", AvailableInChat: true),

        new("Profile and security",
            "Change name, username or email, change password, or delete the account.",
            "/my-account", ReadOnly: false, RequiresConfirmation: false, Tool: null, AvailableInChat: false),

        new("Appearance",
            "Switch between light and dark theme.",
            "/settings", ReadOnly: false, RequiresConfirmation: false, Tool: null, AvailableInChat: false),

        // ---- Things the assistant itself can do (after the user confirms) ----
        new("Create a monthly savings goal",
            "The assistant can add a monthly savings goal amount for you. You confirm before it is saved.",
            null, ReadOnly: false, RequiresConfirmation: true, Tool: "create_monthly_goal", AvailableInChat: true),

        new("Create a wishlist",
            "The assistant can create a new, empty wishlist once your emergency savings goal is reached. You confirm before it is saved.",
            null, ReadOnly: false, RequiresConfirmation: true, Tool: "create_wishlist", AvailableInChat: true),
    };

    public IReadOnlyList<AiCapability> GetAll() => Capabilities;
}
