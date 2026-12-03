using Backend.Data;
using Backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

// Stores chat threads. Every query filters by the signed-in user's id, so a
// user can never read, continue or delete someone else's conversation:
// another user's conversation id behaves exactly like one that doesn't exist.
public interface IAiConversationService
{
    Task<AiConversation> CreateAsync(long userId, string firstMessage, CancellationToken cancellationToken);

    Task<List<AiConversation>> ListAsync(long userId, CancellationToken cancellationToken);

    Task<AiConversation?> GetAsync(long userId, long conversationId, bool includeMessages, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(long userId, long conversationId, CancellationToken cancellationToken);

    Task<AiMessage> AddMessageAsync(AiConversation conversation, string role, string content, int? tokenCount, CancellationToken cancellationToken);

    // Recent messages to send to the model (oldest first).
    Task<List<AiMessage>> GetRecentMessagesAsync(long conversationId, int count, CancellationToken cancellationToken);

    // Messages older than the recent window that are not yet summarized.
    Task<List<AiMessage>> GetUnsummarizedOlderMessagesAsync(AiConversation conversation, int recentCount, CancellationToken cancellationToken);

    Task SaveSummaryAsync(AiConversation conversation, string summary, long throughMessageId, CancellationToken cancellationToken);
}

public class AiConversationService : IAiConversationService
{
    private readonly AppDbContext _db;
    private readonly AiOptions _options;

    public AiConversationService(AppDbContext db, IOptions<AiOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    private IQueryable<AiConversation> Owned(long userId) =>
        _db.AiConversations.Where(c => c.UserId == userId);

    public async Task<AiConversation> CreateAsync(long userId, string firstMessage, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var conversation = new AiConversation
        {
            UserId = userId,
            Title = MakeTitle(firstMessage),
            CreatedAt = now,
            UpdatedAt = now
        };

        _db.AiConversations.Add(conversation);
        await _db.SaveChangesAsync(cancellationToken);

        // Keep storage bounded: drop the oldest threads past the limit.
        var stale = await Owned(userId)
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.ConversationId)
            .Skip(Math.Max(1, _options.MaxConversationsPerUser))
            .Select(c => c.ConversationId)
            .ToListAsync(cancellationToken);

        if (stale.Count > 0)
        {
            await _db.AiMessages.Where(m => stale.Contains(m.ConversationId)).ExecuteDeleteAsync(cancellationToken);
            await Owned(userId).Where(c => stale.Contains(c.ConversationId)).ExecuteDeleteAsync(cancellationToken);
        }

        return conversation;
    }

    public Task<List<AiConversation>> ListAsync(long userId, CancellationToken cancellationToken) =>
        Owned(userId)
            .AsNoTracking()
            .OrderByDescending(c => c.UpdatedAt)
            .ThenByDescending(c => c.ConversationId)
            .ToListAsync(cancellationToken);

    public async Task<AiConversation?> GetAsync(long userId, long conversationId, bool includeMessages, CancellationToken cancellationToken)
    {
        var query = Owned(userId).Where(c => c.ConversationId == conversationId);

        if (includeMessages)
        {
            query = query.Include(c => c.Messages.OrderBy(m => m.MessageId));
        }

        return await query.SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(long userId, long conversationId, CancellationToken cancellationToken)
    {
        var owned = Owned(userId).Where(c => c.ConversationId == conversationId);

        if (!await owned.AnyAsync(cancellationToken))
        {
            return false;
        }

        await _db.AiMessages.Where(m => m.ConversationId == conversationId).ExecuteDeleteAsync(cancellationToken);
        await owned.ExecuteDeleteAsync(cancellationToken);
        return true;
    }

    public async Task<AiMessage> AddMessageAsync(
        AiConversation conversation,
        string role,
        string content,
        int? tokenCount,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var message = new AiMessage
        {
            ConversationId = conversation.ConversationId,
            Role = role,
            Content = content,
            CreatedAt = now,
            TokenCount = tokenCount
        };

        _db.AiMessages.Add(message);
        conversation.UpdatedAt = now;

        if (_db.Entry(conversation).State == EntityState.Detached)
        {
            _db.AiConversations.Attach(conversation);
            _db.Entry(conversation).Property(c => c.UpdatedAt).IsModified = true;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return message;
    }

    public async Task<List<AiMessage>> GetRecentMessagesAsync(long conversationId, int count, CancellationToken cancellationToken)
    {
        var recent = await _db.AiMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.MessageId)
            .Take(Math.Max(1, count))
            .ToListAsync(cancellationToken);

        recent.Reverse();
        return recent;
    }

    public async Task<List<AiMessage>> GetUnsummarizedOlderMessagesAsync(
        AiConversation conversation,
        int recentCount,
        CancellationToken cancellationToken)
    {
        long after = conversation.SummarizedThroughMessageId ?? 0;

        var older = await _db.AiMessages
            .AsNoTracking()
            .Where(m => m.ConversationId == conversation.ConversationId)
            .OrderByDescending(m => m.MessageId)
            .Skip(Math.Max(1, recentCount))
            .Where(m => m.MessageId > after)
            .ToListAsync(cancellationToken);

        older.Reverse();
        return older;
    }

    public async Task SaveSummaryAsync(AiConversation conversation, string summary, long throughMessageId, CancellationToken cancellationToken)
    {
        conversation.HistorySummary = summary;
        conversation.SummarizedThroughMessageId = throughMessageId;

        await Owned(conversation.UserId)
            .Where(c => c.ConversationId == conversation.ConversationId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.HistorySummary, summary)
                .SetProperty(c => c.SummarizedThroughMessageId, throughMessageId),
                cancellationToken);
    }

    public static string MakeTitle(string message)
    {
        string title = FinancialContextService.CleanText(message.ReplaceLineEndings(" "), 60);
        return title.Length == 0 ? "New chat" : title;
    }
}
