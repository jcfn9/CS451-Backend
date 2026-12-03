using Backend.Data;
using Backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

// ==========================================
// Write actions proposed by the assistant
// ==========================================
//
// The model can only *propose* a change. It is stored here, shown to the
// user, and runs only when that same user confirms it through
// POST /api/ai/actions/{id}/confirm. Proposals expire, and live in memory,
// so a server restart simply discards any that were not confirmed.

public static class AiActionTypes
{
    public const string CreateMonthlyGoal = "create_monthly_goal";
    public const string CreateWishlist = "create_wishlist";
}

public class AiPendingAction
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public long UserId { get; init; }
    public long ConversationId { get; init; }
    public string ActionType { get; init; } = "";
    public string Description { get; init; } = "";
    public long? AmountCents { get; init; }
    public string? Name { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public enum AiActionStatus { Completed, NotFound, Rejected }

public record AiActionOutcome(AiActionStatus Status, string Message, long? ConversationId = null);

public interface IAiActionService
{
    AiPendingAction Propose(long userId, long conversationId, string actionType, string description,
        long? amountCents = null, string? name = null);

    AiPendingAction? Get(long userId, string actionId);

    Task<AiActionOutcome> ConfirmAsync(long userId, string actionId, CancellationToken cancellationToken);

    AiActionOutcome Cancel(long userId, string actionId);
}

public class AiActionService : IAiActionService
{
    private readonly IMemoryCache _cache;
    private readonly AppDbContext _db;
    private readonly AiOptions _options;
    private readonly ILogger<AiActionService> _logger;

    public AiActionService(
        IMemoryCache cache,
        AppDbContext db,
        IOptions<AiOptions> options,
        ILogger<AiActionService> logger)
    {
        _cache = cache;
        _db = db;
        _options = options.Value;
        _logger = logger;
    }

    private static string Key(string id) => $"ai-action:{id}";

    public AiPendingAction Propose(long userId, long conversationId, string actionType, string description,
        long? amountCents = null, string? name = null)
    {
        var action = new AiPendingAction
        {
            UserId = userId,
            ConversationId = conversationId,
            ActionType = actionType,
            Description = description,
            AmountCents = amountCents,
            Name = name,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(Math.Max(1, _options.PendingActionMinutes))
        };

        _cache.Set(Key(action.Id), action, action.ExpiresAt);

        _logger.LogInformation(
            "AI proposed action {ActionType} for user {UserId} in conversation {ConversationId}",
            actionType, userId, conversationId);

        return action;
    }

    // Returns the action only to the user it belongs to.
    public AiPendingAction? Get(long userId, string actionId)
    {
        return _cache.TryGetValue(Key(actionId), out AiPendingAction? action) &&
               action is not null &&
               action.UserId == userId &&
               action.ExpiresAt > DateTimeOffset.UtcNow
            ? action
            : null;
    }

    public AiActionOutcome Cancel(long userId, string actionId)
    {
        var action = Get(userId, actionId);

        if (action is null)
        {
            return new AiActionOutcome(AiActionStatus.NotFound, "That change has expired or was already handled.");
        }

        _cache.Remove(Key(actionId));
        return new AiActionOutcome(AiActionStatus.Completed, $"Cancelled: {action.Description}", action.ConversationId);
    }

    public async Task<AiActionOutcome> ConfirmAsync(long userId, string actionId, CancellationToken cancellationToken)
    {
        var action = Get(userId, actionId);

        if (action is null)
        {
            return new AiActionOutcome(AiActionStatus.NotFound, "That change has expired or was already handled.");
        }

        // Single use: remove before running so a double click can't apply it twice.
        _cache.Remove(Key(actionId));

        var outcome = action.ActionType switch
        {
            AiActionTypes.CreateMonthlyGoal => await CreateMonthlyGoalAsync(action, cancellationToken),
            AiActionTypes.CreateWishlist => await CreateWishlistAsync(action, cancellationToken),
            _ => new AiActionOutcome(AiActionStatus.Rejected, "Unknown action.")
        };

        _logger.LogInformation(
            "AI action {ActionType} for user {UserId} finished: {Status}",
            action.ActionType, userId, outcome.Status);

        return outcome with { ConversationId = action.ConversationId };
    }

    // Same rules as MonthlyGoalsController.CreateMonthlyGoal.
    private async Task<AiActionOutcome> CreateMonthlyGoalAsync(AiPendingAction action, CancellationToken cancellationToken)
    {
        if (action.AmountCents is not { } cents || cents <= 0 || cents > 100_000_000_000L)
        {
            return new AiActionOutcome(AiActionStatus.Rejected, "Enter a valid monthly goal amount.");
        }

        _db.MonthlyGoals.Add(new MonthlyGoal { UserId = action.UserId, AmountCents = cents });
        await _db.SaveChangesAsync(cancellationToken);

        return new AiActionOutcome(
            AiActionStatus.Completed,
            $"Done: added a monthly savings goal of {FinancialContextService.FormatDollars(cents)}. It now shows on your Dashboard.");
    }

    // Same rules as WishlistsController.CreateWishlist.
    private async Task<AiActionOutcome> CreateWishlistAsync(AiPendingAction action, CancellationToken cancellationToken)
    {
        string name = (action.Name ?? "").Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            return new AiActionOutcome(AiActionStatus.Rejected, "A wishlist name is required.");
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);

        bool eligible = await _db.EmergencyFunds.AnyAsync(f =>
            f.UserId == action.UserId &&
            f.GoalNumberCents > 0 &&
            f.AmountCents >= f.GoalNumberCents,
            cancellationToken);

        if (!eligible)
        {
            return new AiActionOutcome(
                AiActionStatus.Rejected,
                "Reach your emergency savings goal before creating a wishlist.");
        }

        _db.Wishlists.Add(new Wishlist { UserId = action.UserId, Name = name });
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new AiActionOutcome(
            AiActionStatus.Completed,
            $"Done: created the wishlist \"{name}\". You can add items to it from the Accounts page.");
    }
}
