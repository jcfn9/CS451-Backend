namespace Backend.Models;

// A chat thread with the AI assistant (table AI_Conversations).
public class AiConversation
{
    public long ConversationId { get; set; }
    public long UserId { get; set; }
    public string Title { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    // Condensed version of messages that are too old to send to the model
    // (only used when Ai:SummarizeOlderHistory is on).
    public string? HistorySummary { get; set; }
    public long? SummarizedThroughMessageId { get; set; }

    public List<AiMessage> Messages { get; set; } = new();
}

// One user question or assistant answer (table AI_Messages).
// Tool calls and raw financial data are not stored here.
public class AiMessage
{
    public long MessageId { get; set; }
    public long ConversationId { get; set; }
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public int? TokenCount { get; set; }

    public AiConversation? Conversation { get; set; }
}
