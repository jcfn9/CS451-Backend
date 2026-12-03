namespace Backend.Services.AI;

// ==========================================
// "Ai" section of appsettings.json
// ==========================================

public class AiOptions
{
    public const string SectionName = "Ai";

    // "Mock" (no AI server needed) or "Ollama".
    public string Provider { get; set; } = AiProviderNames.Mock;

    // Most model -> tool -> model round trips allowed per user message.
    public int MaxToolCallsPerRequest { get; set; } = 4;

    // How many recent messages from a conversation are sent to the model.
    public int HistoryMessageLimit { get; set; } = 12;

    // When true, messages older than HistoryMessageLimit are condensed into
    // a stored summary by the model instead of being dropped.
    public bool SummarizeOlderHistory { get; set; } = false;

    // Longest user message accepted, in characters.
    public int MaxMessageLength { get; set; } = 2000;

    // Most conversations a user can keep; oldest are removed past this.
    public int MaxConversationsPerUser { get; set; } = 50;

    // Chat requests allowed per user per minute.
    public int RequestsPerMinute { get; set; } = 20;

    // How long a proposed change waits for the user to confirm it.
    public int PendingActionMinutes { get; set; } = 15;

    // Mock provider only: delay between streamed words (0 in tests).
    public int MockStreamDelayMilliseconds { get; set; } = 25;
}

// ==========================================
// "Ollama" section of appsettings.json
// ==========================================

public class OllamaOptions
{
    public const string SectionName = "Ollama";

    public string BaseUrl { get; set; } = "http://127.0.0.1:11434";

    public string Model { get; set; } = "qwen2.5:3b";

    public int TimeoutSeconds { get; set; } = 180;

    // How long Ollama keeps the model in memory after a request.
    public string KeepAlive { get; set; } = "5m";

    // Context window, in tokens, requested from Ollama.
    public int ContextLength { get; set; } = 8192;

    public double Temperature { get; set; } = 0.3;

    public bool Enabled { get; set; } = true;
}

public static class AiProviderNames
{
    public const string Mock = "Mock";
    public const string Ollama = "Ollama";
}
