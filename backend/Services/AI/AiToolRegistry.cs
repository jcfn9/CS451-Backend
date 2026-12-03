using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Backend.Services.AI;

// ==========================================
// Tools the model may request
// ==========================================
//
// Rules enforced here, whatever the model asks for:
//  * only tools in this allowlist run;
//  * arguments are validated, and unknown arguments are rejected;
//  * the user id always comes from the caller (the signed-in user's JWT),
//    never from the model; no tool takes a user id argument;
//  * tools only call typed C# services: no SQL, no HTTP, no code execution;
//  * write tools never change data, they only create a proposal the user
//    must confirm (see AiActionService).

public record AiToolExecutionContext(long UserId, long ConversationId);

public class AiToolResult
{
    public bool Success { get; init; }

    // JSON handed back to the model.
    public string Content { get; init; } = "";

    public AiPendingAction? PendingAction { get; init; }

    public static AiToolResult Error(string message) => new()
    {
        Success = false,
        Content = JsonSerializer.Serialize(new { error = message }, AiJson.Options)
    };

    public static AiToolResult Ok(object data) => new()
    {
        Success = true,
        Content = JsonSerializer.Serialize(data, AiJson.Options)
    };
}

public interface IAiToolRegistry
{
    IReadOnlyList<AiToolDefinition> Definitions { get; }

    bool IsWriteTool(string name);

    Task<AiToolResult> ExecuteAsync(
        AiToolExecutionContext context,
        AiToolCall call,
        CancellationToken cancellationToken);
}

public class AiToolRegistry : IAiToolRegistry
{
    private readonly IFinancialContextService _finance;
    private readonly IAiCapabilityRegistry _capabilities;
    private readonly IAiActionService _actions;
    private readonly ILogger<AiToolRegistry> _logger;

    private delegate Task<AiToolResult> ToolHandler(
        AiToolExecutionContext context,
        ToolArguments args,
        CancellationToken cancellationToken);

    private record Tool(AiToolDefinition Definition, bool IsWrite, ToolHandler Handler);

    private readonly Dictionary<string, Tool> _tools;

    public AiToolRegistry(
        IFinancialContextService finance,
        IAiCapabilityRegistry capabilities,
        IAiActionService actions,
        ILogger<AiToolRegistry> logger)
    {
        _finance = finance;
        _capabilities = capabilities;
        _actions = actions;
        _logger = logger;

        _tools = BuildTools().ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);
    }

    public IReadOnlyList<AiToolDefinition> Definitions => _tools.Values.Select(t => t.Definition).ToList();

    public bool IsWriteTool(string name) => _tools.TryGetValue(name, out var tool) && tool.IsWrite;

    public async Task<AiToolResult> ExecuteAsync(
        AiToolExecutionContext context,
        AiToolCall call,
        CancellationToken cancellationToken)
    {
        if (!_tools.TryGetValue(call.Name, out var tool))
        {
            _logger.LogWarning("AI requested unknown tool {Tool} for user {UserId}", Safe(call.Name), context.UserId);
            return AiToolResult.Error($"Unknown tool. Available tools: {string.Join(", ", _tools.Keys)}.");
        }

        var args = new ToolArguments(call.Arguments, tool.Definition.Parameters);

        try
        {
            args.RejectUnknown();
            var result = await tool.Handler(context, args, cancellationToken);

            _logger.LogInformation(
                "AI tool {Tool} ran for user {UserId}: {Outcome}",
                call.Name, context.UserId, result.Success ? "ok" : "error");

            return result;
        }
        catch (ToolArgumentException ex)
        {
            _logger.LogInformation("AI tool {Tool} rejected arguments: {Reason}", call.Name, ex.Message);
            return AiToolResult.Error("Invalid arguments: " + ex.Message);
        }
    }

    // ==========================================
    // Tool definitions
    // ==========================================

    private IEnumerable<Tool> BuildTools()
    {
        yield return new Tool(
            Define("get_financial_summary",
                "Overview of the user's finances: budget totals, emergency savings, goal and wishlist counts, " +
                "transaction totals for a month and the last few months, and prepared insights.",
                Props(("month", MonthSchema("Month to summarize, YYYY-MM. Defaults to the current month.")))),
            false,
            async (ctx, args, ct) => AiToolResult.Ok(
                await _finance.GetFinancialSummaryAsync(ctx.UserId, args.OptionalMonth("month"), ct)));

        yield return new Tool(
            Define("get_budget_status",
                "The user's recurring monthly budget: each income and expense line, totals, what is left, " +
                "monthly savings targets, and whether there is a deficit.",
                Props()),
            false,
            async (ctx, _, ct) => AiToolResult.Ok(await _finance.GetBudgetStatusAsync(ctx.UserId, ct)));

        yield return new Tool(
            Define("get_recurring_expenses",
                "Recurring monthly expenses from the budget, largest first, with each one's share of income " +
                "and of total expenses. Use this for 'where does my money go' or category questions.",
                Props()),
            false,
            async (ctx, _, ct) => AiToolResult.Ok(await _finance.GetRecurringExpensesAsync(ctx.UserId, ct)));

        yield return new Tool(
            Define("get_savings_goals",
                "Emergency savings balance and goal, monthly savings target amounts, and wishlists with item counts.",
                Props()),
            false,
            async (ctx, _, ct) => AiToolResult.Ok(await _finance.GetSavingsGoalsAsync(ctx.UserId, ct)));

        yield return new Tool(
            Define("get_transaction_history",
                "Recorded transactions (date and amount) for one month, with count, total, average, largest and smallest.",
                Props(
                    ("month", MonthSchema("Month, YYYY-MM. Defaults to the current month.")),
                    ("limit", new JsonObject
                    {
                        ["type"] = "integer",
                        ["minimum"] = 1,
                        ["maximum"] = FinancialContextService.MaxTransactions,
                        ["description"] = "Most transactions to list (default 20)."
                    }))),
            false,
            async (ctx, args, ct) => AiToolResult.Ok(await _finance.GetTransactionHistoryAsync(
                ctx.UserId,
                args.OptionalMonth("month") ?? FinancialContextService.CurrentMonth(),
                args.OptionalInt("limit", 1, FinancialContextService.MaxTransactions) ?? 20,
                ct)));

        yield return new Tool(
            Define("compare_monthly_activity",
                "Compare total recorded transactions between two months.",
                Props(
                    ("first_month", MonthSchema("Earlier month, YYYY-MM.")),
                    ("second_month", MonthSchema("Later month, YYYY-MM."))),
                "first_month", "second_month"),
            false,
            async (ctx, args, ct) => AiToolResult.Ok(await _finance.CompareMonthlyActivityAsync(
                ctx.UserId, args.RequiredMonth("first_month"), args.RequiredMonth("second_month"), ct)));

        yield return new Tool(
            Define("get_available_website_features",
                "Features the website offers, which page each is on, and what the assistant can do itself.",
                Props()),
            false,
            (_, _, _) => Task.FromResult(AiToolResult.Ok(_capabilities.GetAll())));

        // ---- Write tools: propose only, the user must confirm ----

        yield return new Tool(
            Define("create_monthly_goal",
                "Propose adding a monthly savings goal. Nothing is saved until the user presses Confirm.",
                Props(("amount_dollars", new JsonObject
                {
                    ["type"] = "number",
                    ["minimum"] = 0.01,
                    ["maximum"] = 1_000_000_000,
                    ["description"] = "Goal amount in US dollars, e.g. 250 or 99.50."
                })),
                "amount_dollars"),
            true,
            (ctx, args, _) =>
            {
                long cents = args.RequiredDollarsAsCents("amount_dollars");
                var action = _actions.Propose(
                    ctx.UserId, ctx.ConversationId, AiActionTypes.CreateMonthlyGoal,
                    $"Add a monthly savings goal of {FinancialContextService.FormatDollars(cents)}",
                    amountCents: cents);
                return Task.FromResult(PendingResult(action));
            });

        yield return new Tool(
            Define("create_wishlist",
                "Propose creating a new empty wishlist. Only works after the emergency savings goal is reached. " +
                "Nothing is saved until the user presses Confirm.",
                Props(("name", new JsonObject
                {
                    ["type"] = "string",
                    ["minLength"] = 1,
                    ["maxLength"] = 100,
                    ["description"] = "Wishlist name."
                })),
                "name"),
            true,
            (ctx, args, _) =>
            {
                string name = args.RequiredString("name", 100);
                var action = _actions.Propose(
                    ctx.UserId, ctx.ConversationId, AiActionTypes.CreateWishlist,
                    $"Create a wishlist named \"{name}\"",
                    name: name);
                return Task.FromResult(PendingResult(action));
            });
    }

    private static AiToolResult PendingResult(AiPendingAction action) => new()
    {
        Success = true,
        PendingAction = action,
        Content = JsonSerializer.Serialize(new
        {
            status = "awaiting_user_confirmation",
            proposal = action.Description,
            instruction = "Nothing has been saved. Tell the user to press Confirm or Cancel below your message."
        }, AiJson.Options)
    };

    // ==========================================
    // Schema helpers
    // ==========================================

    private static AiToolDefinition Define(string name, string description, JsonObject properties, params string[] required)
    {
        var parameters = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["additionalProperties"] = false
        };

        if (required.Length > 0)
        {
            parameters["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray());
        }

        return new AiToolDefinition { Name = name, Description = description, Parameters = parameters };
    }

    private static JsonObject Props(params (string Name, JsonObject Schema)[] properties)
    {
        var result = new JsonObject();
        foreach (var (name, schema) in properties)
        {
            result[name] = schema;
        }
        return result;
    }

    private static JsonObject MonthSchema(string description) => new()
    {
        ["type"] = "string",
        ["pattern"] = "^[0-9]{4}-[0-9]{2}$",
        ["description"] = description
    };

    private static string Safe(string value) =>
        FinancialContextService.CleanText(value, 40);
}

// ==========================================
// Argument validation
// ==========================================

public class ToolArgumentException : Exception
{
    public ToolArgumentException(string message) : base(message) { }
}

internal class ToolArguments
{
    private readonly JsonObject _args;
    private readonly HashSet<string> _allowed;
    private readonly HashSet<string> _required;

    public ToolArguments(JsonObject args, JsonObject schema)
    {
        _args = args;
        _allowed = (schema["properties"] as JsonObject)?.Select(p => p.Key).ToHashSet() ?? new();
        _required = (schema["required"] as JsonArray)?.Select(r => r!.GetValue<string>()).ToHashSet() ?? new();
    }

    public void RejectUnknown()
    {
        var unknown = _args.Select(a => a.Key).Where(k => !_allowed.Contains(k)).ToList();

        if (unknown.Count > 0)
        {
            throw new ToolArgumentException(
                $"unexpected argument(s): {string.Join(", ", unknown.Select(k => FinancialContextService.CleanText(k, 30)))}.");
        }

        foreach (var name in _required)
        {
            if (_args[name] is null)
            {
                throw new ToolArgumentException($"'{name}' is required.");
            }
        }
    }

    private bool TryGetString(string name, out string value)
    {
        value = "";
        if (_args[name] is JsonValue node && node.TryGetValue(out string? text) && text is not null)
        {
            value = text.Trim();
            return true;
        }
        return false;
    }

    public string? OptionalMonth(string name)
    {
        if (_args[name] is null)
        {
            return null;
        }

        if (!TryGetString(name, out var month) ||
            month.Length != 7 ||
            !DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            throw new ToolArgumentException($"'{name}' must be a month in YYYY-MM format.");
        }

        return month;
    }

    public string RequiredMonth(string name) =>
        OptionalMonth(name) ?? throw new ToolArgumentException($"'{name}' is required.");

    public int? OptionalInt(string name, int min, int max)
    {
        if (_args[name] is null)
        {
            return null;
        }

        // Small models sometimes send 20.0 or "20" for an integer.
        double? value = _args[name] switch
        {
            JsonValue v when v.TryGetValue(out double d) => d,
            JsonValue v when v.TryGetValue(out string? s) &&
                double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) => p,
            _ => null
        };

        if (value is { } number && number == Math.Floor(number) && number >= min && number <= max)
        {
            return (int)number;
        }

        throw new ToolArgumentException($"'{name}' must be a whole number from {min} to {max}.");
    }

    public long RequiredDollarsAsCents(string name)
    {
        decimal? amount = _args[name] switch
        {
            JsonValue v when v.TryGetValue(out decimal m) => m,
            JsonValue v when v.TryGetValue(out double d) && double.IsFinite(d) => (decimal)d,
            JsonValue v when v.TryGetValue(out string? s) &&
                decimal.TryParse(s?.Trim().TrimStart('$').Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) => p,
            _ => null
        };

        if (amount is not { } dollars || dollars < 0.01m || dollars > 1_000_000_000m)
        {
            throw new ToolArgumentException($"'{name}' must be a dollar amount between 0.01 and 1,000,000,000.");
        }

        return (long)Math.Round(dollars * 100m, MidpointRounding.AwayFromZero);
    }

    public string RequiredString(string name, int maxLength)
    {
        if (!TryGetString(name, out var value) || value.Length == 0)
        {
            throw new ToolArgumentException($"'{name}' is required.");
        }

        if (value.Length > maxLength || value.Any(char.IsControl))
        {
            throw new ToolArgumentException($"'{name}' must be at most {maxLength} characters of plain text.");
        }

        return value;
    }
}
