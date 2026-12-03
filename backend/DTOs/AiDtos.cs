using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs;

// ==========================================
// AI assistant API shapes (/api/ai/...)
// ==========================================

public class AiChatRequest
{
    // Leave out to start a new conversation.
    public long? ConversationId { get; set; }

    [Required]
    [StringLength(4000, MinimumLength = 1)]
    public string Message { get; set; } = "";
}

public class AiMessageResponse
{
    public long MessageId { get; set; }
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class AiPendingActionResponse
{
    public string ActionId { get; set; } = "";
    public string ActionType { get; set; } = "";
    public string Description { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

public class AiChatResponse
{
    public long ConversationId { get; set; }
    public string ConversationTitle { get; set; } = "";
    public AiMessageResponse Message { get; set; } = new();

    // Changes the assistant proposed; each needs the user to confirm.
    public List<AiPendingActionResponse> PendingActions { get; set; } = new();

    // Tools the assistant used to answer (for "Looked at your budget…" hints).
    public List<string> ToolsUsed { get; set; } = new();
}

public class AiConversationSummaryResponse
{
    public long ConversationId { get; set; }
    public string Title { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AiConversationResponse : AiConversationSummaryResponse
{
    public List<AiMessageResponse> Messages { get; set; } = new();
}

public class AiStatusResponse
{
    public bool Enabled { get; set; }
    public bool Available { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public bool ModelAvailable { get; set; }
    public bool IsMock { get; set; }
    public string Message { get; set; } = "";
    public List<string> SuggestedQuestions { get; set; } = new();
}

public class AiCapabilityResponse
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Page { get; set; }
    public bool ReadOnly { get; set; }
    public bool RequiresConfirmation { get; set; }
    public bool AvailableInChat { get; set; }
}

public class AiActionResultResponse
{
    public string Status { get; set; } = "";
    public string Message { get; set; } = "";

    // The confirmation note saved into the conversation, if any.
    public AiMessageResponse? ConversationMessage { get; set; }
}
