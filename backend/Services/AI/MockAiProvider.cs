using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

// ==========================================
// Stand-in for a real model (Ai:Provider = "Mock")
// ==========================================
//
// Deterministic, needs no AI server, and never reads the database itself.
// It behaves like a tool-calling model: it picks a tool from keywords in the
// user's message, then words its answer from the tool result the
// orchestrator hands back. That exercises the whole pipeline (tools,
// ownership checks, confirmations, streaming) during development.
//
// Test hooks: a message containing "[mock:unavailable]", "[mock:timeout]"
// or "[mock:model-missing]" makes the provider fail in that way.
public partial class MockAiProvider : IAiProvider
{
    private readonly AiOptions _options;

    public MockAiProvider(IOptions<AiOptions> options)
    {
        _options = options.Value;
    }

    public string Name => AiProviderNames.Mock;

    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    public Task<AiProviderStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new AiProviderStatus
        {
            Provider = Name,
            Enabled = true,
            Available = true,
            Model = "mock",
            ModelAvailable = true,
            Message = "Demo mode: answers come from a built-in mock, not a real AI model."
        });

    public Task<AiResponse> GenerateAsync(AiRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Respond(request));
    }

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var response = Respond(request);

        if (response.HasToolCalls)
        {
            yield return new AiStreamChunk { ToolCalls = response.ToolCalls };
        }
        else
        {
            foreach (var word in Regex.Split(response.Content, @"(?<=\s)"))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (_options.MockStreamDelayMilliseconds > 0)
                {
                    await Task.Delay(_options.MockStreamDelayMilliseconds, cancellationToken);
                }

                yield return new AiStreamChunk { ContentDelta = word };
            }
        }

        yield return new AiStreamChunk { Done = true, PromptTokens = 0, CompletionTokens = 0 };
    }

    // ==========================================
    // Decide what to say
    // ==========================================

    private AiResponse Respond(AiRequest request)
    {
        var last = request.Messages.LastOrDefault();
        var lastUser = request.Messages.LastOrDefault(m => m.Role == AiRoles.User)?.Content ?? "";

        ThrowForTestHooks(lastUser);

        if (request.ResponseFormat is not null || request.Tools.Count == 0)
        {
            // Used for history summaries and other tool-less calls.
            return Text("- The user asked about their budget and savings.");
        }

        if (last?.Role == AiRoles.Tool)
        {
            return Text(DescribeToolResult(last.ToolName ?? "", last.Content));
        }

        var call = ChooseTool(lastUser, request.Tools.Select(t => t.Name).ToHashSet());

        return call is null
            ? Text("I'm the budgeting assistant (running in demo mode). I can look at your budget, savings goals, " +
                   "recurring expenses and transactions, compare months, explain website features, and set up a " +
                   "monthly savings goal for you. What would you like to know?")
            : new AiResponse { ToolCalls = new List<AiToolCall> { call }, Model = "mock" };
    }

    private static AiResponse Text(string content) => new() { Content = content, Model = "mock" };

    private static void ThrowForTestHooks(string message)
    {
        if (message.Contains("[mock:unavailable]", StringComparison.OrdinalIgnoreCase))
            throw new AiProviderException(AiProviderErrorKind.Unavailable, "Mock: simulated unavailable provider.");
        if (message.Contains("[mock:timeout]", StringComparison.OrdinalIgnoreCase))
            throw new AiProviderException(AiProviderErrorKind.Timeout, "Mock: simulated timeout.");
        if (message.Contains("[mock:model-missing]", StringComparison.OrdinalIgnoreCase))
            throw new AiProviderException(AiProviderErrorKind.ModelNotFound, "Mock: simulated missing model.");
    }

    internal static AiToolCall? ChooseTool(string message, ISet<string> available)
    {
        string text = message.ToLowerInvariant();
        bool wantsChange = Regex.IsMatch(text, @"\b(set|create|add|make|start|new)\b");

        AiToolCall? Call(string name, JsonObject? args = null) =>
            available.Contains(name) ? new AiToolCall { Name = name, Arguments = args ?? new JsonObject() } : null;

        if (wantsChange && text.Contains("goal"))
        {
            var amount = AmountRegex().Match(text);
            if (amount.Success &&
                decimal.TryParse(amount.Groups["n"].Value.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var dollars))
            {
                return Call("create_monthly_goal", new JsonObject { ["amount_dollars"] = dollars });
            }
        }

        if (wantsChange && text.Contains("wishlist"))
        {
            var name = WishlistNameRegex().Match(message);
            if (name.Success)
            {
                return Call("create_wishlist", new JsonObject { ["name"] = name.Groups[1].Value.Trim() });
            }
        }

        DateTime now = DateTime.UtcNow;
        string thisMonth = now.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string lastMonth = now.AddMonths(-1).ToString("yyyy-MM", CultureInfo.InvariantCulture);

        if (Regex.IsMatch(text, @"\b(compare|compared|versus|vs)\b"))
            return Call("compare_monthly_activity", new JsonObject { ["first_month"] = lastMonth, ["second_month"] = thisMonth });
        if (Regex.IsMatch(text, @"transaction|spent|recent activity"))
            return Call("get_transaction_history", new JsonObject { ["month"] = thisMonth });
        if (Regex.IsMatch(text, @"expense|where does my money|biggest|categor"))
            return Call("get_recurring_expenses");
        if (Regex.IsMatch(text, @"emergency|saving|goal|wishlist"))
            return Call("get_savings_goals");
        if (Regex.IsMatch(text, @"budget|income|left over|afford"))
            return Call("get_budget_status");
        if (Regex.IsMatch(text, @"website|feature|what can|how do i|where (do|can) i|page"))
            return Call("get_available_website_features");
        if (Regex.IsMatch(text, @"summary|overview|how am i doing|doing financially"))
            return Call("get_financial_summary");

        return null;
    }

    // "$250", "$1,200.50" or "250 dollars"
    [GeneratedRegex(@"\$\s?(?<n>[0-9][0-9,]*(?:\.[0-9]{1,2})?)|(?<n>[0-9][0-9,]*(?:\.[0-9]{1,2})?)\s?dollars")]
    private static partial Regex AmountRegex();

    [GeneratedRegex("(?:called|named)\\s+[\"']?([^\"'.!?]{1,100})", RegexOptions.IgnoreCase)]
    private static partial Regex WishlistNameRegex();

    // ==========================================
    // Word the answer from a tool result
    // ==========================================

    private static string DescribeToolResult(string tool, string content)
    {
        JsonObject? data;
        try
        {
            data = JsonNode.Parse(content) as JsonObject;
        }
        catch
        {
            data = null;
        }

        if (data is null)
            return "I couldn't read that information just now. Please try again.";

        if (data["error"] is JsonNode error)
            return $"I couldn't look that up: {error.GetValue<string>()}";

        if (data["status"]?.GetValue<string>() == "awaiting_user_confirmation")
            return $"I've prepared this change: {data["proposal"]?.GetValue<string>()}. " +
                   "Nothing is saved yet. Press Confirm to save it, or Cancel to discard it.";

        return tool switch
        {
            "get_budget_status" => DescribeBudget(data),
            "get_recurring_expenses" => DescribeExpenses(data),
            "get_savings_goals" => DescribeSavings(data),
            "get_transaction_history" => DescribeTransactions(data),
            "compare_monthly_activity" => DescribeComparison(data),
            "get_financial_summary" => DescribeSummary(data),
            _ => "Here's what the website offers: Dashboard (overview), Budget (record recurring income and " +
                 "expenses), Accounts (emergency savings and, once your goal is reached, wishlists), Financial " +
                 "Summary (transactions by month), My Account and Settings. I can also set up a monthly savings " +
                 "goal for you after you confirm it."
        };
    }

    private static string DescribeBudget(JsonObject b)
    {
        if (b["hasBudget"]?.GetValue<bool>() != true)
            return "You haven't recorded a budget yet. Open the Budget page and add your monthly income and " +
                   "recurring expenses, then I can tell you how it looks.";

        var text = new StringBuilder();
        text.Append($"Your recorded monthly income is {Money(b["totalMonthlyIncome"])} and your recurring expenses " +
                    $"are {Money(b["totalMonthlyExpenses"])}");
        if (b["expensePercentOfIncome"] is JsonValue pct)
            text.Append($" ({pct.GetValue<decimal>():0.#}% of income)");
        text.Append($", which leaves {Money(b["remainingPerMonth"])} a month.");

        if (b["hasDeficit"]?.GetValue<bool>() == true)
            text.Append(" Your expenses are higher than your income, so trimming the largest expense is the first place to look.");
        else if (b["targetsExceedBudget"]?.GetValue<bool>() == true)
            text.Append($" Your monthly savings goals ({Money(b["monthlySavingsTargets"])}) are more than what's left, so they may be hard to hit.");
        else
            text.Append(" That's a surplus, so you have room to put money toward savings.");

        return text.ToString();
    }

    private static string DescribeExpenses(JsonObject e)
    {
        var items = (e["expenses"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().Take(3).ToList();

        if (items.Count == 0)
            return "You don't have any recurring expenses recorded. You can add them on the Budget page.";

        var list = string.Join("\n", items.Select(i =>
            $"- {i["name"]?.GetValue<string>()}: {Money(i["amount"])}" +
            (i["percentOfIncome"] is JsonValue p ? $" ({p.GetValue<decimal>():0.#}% of income)" : "")));

        return $"Your biggest recurring expenses are:\n{list}\n\nAltogether your recurring expenses come to " +
               $"{Money(e["totalMonthlyExpenses"])} a month.";
    }

    private static string DescribeSavings(JsonObject s)
    {
        var text = new StringBuilder();

        if (s["emergencyFund"] is JsonObject fund)
        {
            text.Append(fund["goalReached"]?.GetValue<bool>() == true
                ? $"You've reached your emergency savings goal: {Money(fund["balance"])} saved against a goal of {Money(fund["goal"])}."
                : $"You have {Money(fund["balance"])} of your {Money(fund["goal"])} emergency savings goal " +
                  $"({fund["progressPercent"]?.GetValue<decimal>():0.#}%), so {Money(fund["remaining"])} to go.");
        }
        else
        {
            text.Append("You haven't set up emergency savings yet. You can create a goal on the Accounts page.");
        }

        int goals = (s["monthlySavingsTargets"] as JsonArray)?.Count ?? 0;
        text.Append(goals > 0
            ? $" You also have {goals} monthly savings goal(s) totalling {Money(s["totalMonthlySavingsTargets"])}."
            : " You don't have any monthly savings goals yet; I can set one up if you tell me an amount.");

        int wishlists = (s["wishlists"] as JsonArray)?.Count ?? 0;
        if (wishlists > 0)
            text.Append($" You have {wishlists} wishlist(s).");

        return text.ToString();
    }

    private static string DescribeTransactions(JsonObject t)
    {
        int count = t["transactionCount"]?.GetValue<int>() ?? 0;
        string month = t["month"]?.GetValue<string>() ?? "this month";

        return count == 0
            ? $"There are no transactions recorded for {month}. You can add them on the Financial Summary page."
            : $"In {month} you have {count} recorded transaction(s) totalling {Money(t["total"])}. " +
              $"The largest was {Money(t["largest"])} and the average was {Money(t["average"])}.";
    }

    private static string DescribeComparison(JsonObject c)
    {
        var first = c["first"] as JsonObject;
        var second = c["second"] as JsonObject;
        decimal diff = c["difference"]?.GetValue<decimal>() ?? 0;

        return $"{second?["month"]?.GetValue<string>()}: {Money(second?["total"])} across " +
               $"{second?["transactionCount"]?.GetValue<int>()} transaction(s). " +
               $"{first?["month"]?.GetValue<string>()}: {Money(first?["total"])} across " +
               $"{first?["transactionCount"]?.GetValue<int>()} transaction(s). " +
               (diff == 0 ? "That's the same total." :
                   $"That's {Money(JsonValue.Create(Math.Abs(diff)))} {(diff > 0 ? "more" : "less")} than the earlier month.");
    }

    private static string DescribeSummary(JsonObject s)
    {
        var budget = s["budget"] as JsonObject;
        var insight = (s["insights"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();

        return (budget is null ? "" : DescribeBudget(budget) + " ") +
               (insight is null ? "" : $"{insight["title"]?.GetValue<string>()}: {insight["message"]?.GetValue<string>()}");
    }

    private static string Money(JsonNode? node)
    {
        decimal value = node is JsonValue v && v.TryGetValue(out decimal d) ? d : 0m;
        return (value < 0 ? "-$" : "$") + Math.Abs(value).ToString("N2", CultureInfo.InvariantCulture);
    }
}
