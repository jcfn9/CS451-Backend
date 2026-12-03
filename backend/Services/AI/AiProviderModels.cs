using System.Text.Json;
using System.Text.Json.Nodes;

namespace Backend.Services.AI;

// Provider-neutral request/response types. Nothing in here is specific to
// Ollama, so another inference provider can be added behind IAiProvider.

public static class AiRoles
{
    public const string System = "system";
    public const string User = "user";
    public const string Assistant = "assistant";
    public const string Tool = "tool";
}

public class AiChatMessage
{
    public string Role { get; set; } = AiRoles.User;

    public string Content { get; set; } = "";

    // Set on assistant messages that asked for tools.
    public List<AiToolCall>? ToolCalls { get; set; }

    // Set on tool-result messages: which tool produced this content.
    public string? ToolName { get; set; }

    public static AiChatMessage System(string content) =>
        new() { Role = AiRoles.System, Content = content };

    public static AiChatMessage User(string content) =>
        new() { Role = AiRoles.User, Content = content };

    public static AiChatMessage Assistant(
        string content,
        List<AiToolCall>? toolCalls = null) =>
        new()
        {
            Role = AiRoles.Assistant,
            Content = content,
            ToolCalls = toolCalls
        };

    public static AiChatMessage ToolResult(string toolName, string content) =>
        new() { Role = AiRoles.Tool, ToolName = toolName, Content = content };
}

public class AiToolDefinition
{
    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    // JSON Schema describing the tool's arguments.
    public JsonObject Parameters { get; set; } = new();
}

public class AiToolCall
{
    public string Name { get; set; } = "";

    // Raw arguments as the model produced them. Always validated
    // by AiToolRegistry before anything runs.
    public JsonObject Arguments { get; set; } = new();
}

public class AiRequest
{
    public List<AiChatMessage> Messages { get; set; } = new();

    // Tools the model may request. Empty = plain chat.
    public List<AiToolDefinition> Tools { get; set; } = new();

    // null = free text, "json" = any JSON object,
    // or a JSON Schema object for structured output.
    public JsonNode? ResponseFormat { get; set; }
}

public class AiResponse
{
    public string Content { get; set; } = "";

    public List<AiToolCall> ToolCalls { get; set; } = new();

    public string Model { get; set; } = "";

    public int? PromptTokens { get; set; }

    public int? CompletionTokens { get; set; }

    public bool HasToolCalls => ToolCalls.Count > 0;
}

// One piece of a streamed response: a text delta, tool calls,
// or the final chunk (Done = true) carrying token counts.
public class AiStreamChunk
{
    public string ContentDelta { get; set; } = "";

    public List<AiToolCall> ToolCalls { get; set; } = new();

    public bool Done { get; set; }

    public int? PromptTokens { get; set; }

    public int? CompletionTokens { get; set; }
}

public class AiProviderStatus
{
    public string Provider { get; set; } = "";

    public bool Enabled { get; set; }

    // The inference server answered.
    public bool Available { get; set; }

    public string Model { get; set; } = "";

    // The configured model is installed on the server.
    public bool ModelAvailable { get; set; }

    // Safe to show to users; never contains internal URLs.
    public string Message { get; set; } = "";
}

public enum AiProviderErrorKind
{
    Disabled,
    Unavailable,
    ModelNotFound,
    Timeout,
    InvalidResponse,
    Failed
}

// Thrown by providers for every expected failure. Message is safe to log;
// UserMessage is safe to show to website users.
public class AiProviderException : Exception
{
    public AiProviderErrorKind Kind { get; }

    public AiProviderException(
        AiProviderErrorKind kind,
        string message,
        Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
    }

    public string UserMessage => Kind switch
    {
        AiProviderErrorKind.Disabled =>
            "The AI assistant is turned off right now.",
        AiProviderErrorKind.Timeout =>
            "The AI assistant took too long to answer. Please try again.",
        _ =>
            "The AI assistant is temporarily unavailable. Please try again later."
    };
}

internal static class AiJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };
}
