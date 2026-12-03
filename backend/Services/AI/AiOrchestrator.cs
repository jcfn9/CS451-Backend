using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Backend.DTOs;
using Backend.Models;
using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

// ==========================================
// Events produced while answering one message
// ==========================================
// The streaming endpoint sends these to the browser as they happen;
// the non-streaming endpoint just collects them into one response.

public abstract record AiChatEvent;

public record AiConversationStartedEvent(long ConversationId, string Title, bool IsNew) : AiChatEvent;

public record AiToolUsedEvent(string Tool) : AiChatEvent;

public record AiTextDeltaEvent(string Text) : AiChatEvent;

public record AiActionProposedEvent(AiPendingActionResponse Action) : AiChatEvent;

public record AiCompletedEvent(AiChatResponse Response) : AiChatEvent;

public record AiFailedEvent(string Code, string Message) : AiChatEvent;

public interface IAiOrchestrator
{
    // Returns null when conversationId is given but isn't one of the user's.
    Task<AiConversation?> GetOrCreateConversationAsync(long userId, long? conversationId, string message, CancellationToken cancellationToken);

    IAsyncEnumerable<AiChatEvent> RunAsync(long userId, AiConversation conversation, bool isNew, string message, bool stream, CancellationToken cancellationToken);
}

public partial class AiOrchestrator : IAiOrchestrator
{
    public const int MaxReplyLength = 8000;

    private const string EmptyReplyFallback =
        "Sorry, I couldn't come up with an answer to that. Could you rephrase the question?";

    private readonly IAiProvider _provider;
    private readonly IAiToolRegistry _tools;
    private readonly IAiPromptService _prompts;
    private readonly IAiConversationService _conversations;
    private readonly AiOptions _options;
    private readonly ILogger<AiOrchestrator> _logger;

    public AiOrchestrator(
        IAiProvider provider,
        IAiToolRegistry tools,
        IAiPromptService prompts,
        IAiConversationService conversations,
        IOptions<AiOptions> options,
        ILogger<AiOrchestrator> logger)
    {
        _provider = provider;
        _tools = tools;
        _prompts = prompts;
        _conversations = conversations;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<AiConversation?> GetOrCreateConversationAsync(
        long userId,
        long? conversationId,
        string message,
        CancellationToken cancellationToken)
    {
        return conversationId is { } id
            ? await _conversations.GetAsync(userId, id, includeMessages: false, cancellationToken)
            : await _conversations.CreateAsync(userId, message, cancellationToken);
    }

    public async IAsyncEnumerable<AiChatEvent> RunAsync(
        long userId,
        AiConversation conversation,
        bool isNew,
        string message,
        bool stream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (conversation.UserId != userId)
        {
            // Defence in depth: callers already load conversations by owner.
            throw new InvalidOperationException("Conversation does not belong to this user.");
        }

        var timer = Stopwatch.StartNew();
        yield return new AiConversationStartedEvent(conversation.ConversationId, conversation.Title, isNew);

        // Save the question first so it isn't lost if the model fails.
        await _conversations.AddMessageAsync(conversation, AiRoles.User, message, null, cancellationToken);

        var messages = await BuildMessagesAsync(conversation, cancellationToken);
        var context = new AiToolExecutionContext(userId, conversation.ConversationId);
        var pendingActions = new List<AiPendingActionResponse>();
        var toolsUsed = new List<string>();
        int toolCalls = 0;
        int rounds = 0;
        string finalText = "";
        int? completionTokens = null;
        AiFailedEvent? failure = null;

        // Each round: ask the model; if it wants tools, run them and ask again.
        // When the tool budget is spent, tools are withheld so it must answer.
        while (failure is null)
        {
            rounds++;
            bool toolsAllowed = toolCalls < _options.MaxToolCallsPerRequest;
            var request = new AiRequest
            {
                Messages = messages,
                Tools = toolsAllowed ? _tools.Definitions.ToList() : new List<AiToolDefinition>()
            };

            var text = new StringBuilder();
            var calls = new List<AiToolCall>();

            // C# can't yield inside try/catch, so provider errors are captured
            // by the enumerator helper and surfaced as a failure event.
            var outcome = new ProviderOutcome();

            await foreach (var chunk in ReadProviderAsync(request, stream, outcome, cancellationToken))
            {
                if (chunk.ContentDelta.Length > 0)
                {
                    text.Append(chunk.ContentDelta);
                    if (stream)
                    {
                        yield return new AiTextDeltaEvent(chunk.ContentDelta);
                    }
                }

                calls.AddRange(chunk.ToolCalls);
                completionTokens = chunk.CompletionTokens ?? completionTokens;
            }

            if (outcome.Error is { } error)
            {
                failure = new AiFailedEvent(error.Kind.ToString(), error.UserMessage);
                _logger.LogWarning(
                    "AI provider {Provider} failed for user {UserId} conversation {ConversationId}: {Kind} {Error}",
                    _provider.Name, userId, conversation.ConversationId, error.Kind, error.Message);
                break;
            }

            if (calls.Count == 0 || !toolsAllowed)
            {
                finalText = text.ToString();
                break;
            }

            messages.Add(AiChatMessage.Assistant(text.ToString(), calls));

            foreach (var call in calls)
            {
                AiToolResult result;

                if (toolCalls >= _options.MaxToolCallsPerRequest)
                {
                    result = AiToolResult.Error("Tool limit reached for this question. Answer with what you have.");
                }
                else
                {
                    toolCalls++;
                    toolsUsed.Add(call.Name);
                    yield return new AiToolUsedEvent(call.Name);
                    result = await _tools.ExecuteAsync(context, call, cancellationToken);
                }

                if (result.PendingAction is { } pending)
                {
                    var dto = ToDto(pending);
                    pendingActions.Add(dto);
                    yield return new AiActionProposedEvent(dto);
                }

                messages.Add(AiChatMessage.ToolResult(call.Name, result.Content));
            }
        }

        if (failure is not null)
        {
            yield return failure;
            yield break;
        }

        finalText = CleanReply(finalText);

        if (finalText.Length == 0)
        {
            finalText = pendingActions.Count > 0
                ? "I've prepared that change. Press Confirm to save it, or Cancel to discard it."
                : EmptyReplyFallback;
        }

        var saved = await _conversations.AddMessageAsync(
            conversation, AiRoles.Assistant, finalText, completionTokens, cancellationToken);

        _logger.LogInformation(
            "AI answered user {UserId} conversation {ConversationId} via {Provider} in {Ms} ms " +
            "({Rounds} rounds, tools: {Tools}, prompt {PromptVersion})",
            userId, conversation.ConversationId, _provider.Name, timer.ElapsedMilliseconds,
            rounds, toolsUsed.Count == 0 ? "none" : string.Join(",", toolsUsed), _prompts.SystemPromptVersion);

        yield return new AiCompletedEvent(new AiChatResponse
        {
            ConversationId = conversation.ConversationId,
            ConversationTitle = conversation.Title,
            Message = ToDto(saved),
            PendingActions = pendingActions,
            ToolsUsed = toolsUsed.Distinct().ToList()
        });
    }

    // ==========================================
    // Prompt + history
    // ==========================================

    private async Task<List<AiChatMessage>> BuildMessagesAsync(AiConversation conversation, CancellationToken cancellationToken)
    {
        int limit = Math.Max(2, _options.HistoryMessageLimit);

        if (_options.SummarizeOlderHistory)
        {
            await TrySummarizeOlderHistoryAsync(conversation, limit, cancellationToken);
        }

        var messages = new List<AiChatMessage> { AiChatMessage.System(_prompts.BuildSystemPrompt(DateTime.UtcNow)) };

        if (!string.IsNullOrWhiteSpace(conversation.HistorySummary))
        {
            messages.Add(AiChatMessage.System(_prompts.BuildHistorySummaryMessage(conversation.HistorySummary)));
        }

        // Only the most recent messages are sent; older ones are dropped
        // (or summarized above) to keep requests small.
        var recent = await _conversations.GetRecentMessagesAsync(conversation.ConversationId, limit, cancellationToken);

        messages.AddRange(recent.Select(m => m.Role == AiRoles.User
            ? AiChatMessage.User(m.Content)
            : AiChatMessage.Assistant(m.Content)));

        return messages;
    }

    private async Task TrySummarizeOlderHistoryAsync(AiConversation conversation, int recentCount, CancellationToken cancellationToken)
    {
        try
        {
            var older = await _conversations.GetUnsummarizedOlderMessagesAsync(conversation, recentCount, cancellationToken);

            if (older.Count < 4)
            {
                return;
            }

            var prompt = _prompts.BuildHistorySummaryPrompt(
                conversation.HistorySummary,
                older.Select(m => new AiChatMessage { Role = m.Role, Content = m.Content }));

            var response = await _provider.GenerateAsync(
                new AiRequest { Messages = new() { AiChatMessage.User(prompt) } },
                cancellationToken);

            string summary = CleanReply(response.Content);

            if (summary.Length > 0)
            {
                await _conversations.SaveSummaryAsync(
                    conversation, summary[..Math.Min(summary.Length, 2000)], older[^1].MessageId, cancellationToken);
            }
        }
        catch (AiProviderException ex)
        {
            // A summary is nice to have; answer without it.
            _logger.LogInformation("Skipped history summary for conversation {ConversationId}: {Kind}",
                conversation.ConversationId, ex.Kind);
        }
    }

    // ==========================================
    // Provider access
    // ==========================================

    private sealed class ProviderOutcome
    {
        public AiProviderException? Error { get; set; }
    }

    private async IAsyncEnumerable<AiStreamChunk> ReadProviderAsync(
        AiRequest request,
        bool stream,
        ProviderOutcome outcome,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!stream)
        {
            AiResponse? response = null;
            try
            {
                response = await _provider.GenerateAsync(request, cancellationToken);
            }
            catch (AiProviderException ex)
            {
                outcome.Error = ex;
            }

            if (response is not null)
            {
                yield return new AiStreamChunk
                {
                    ContentDelta = response.Content,
                    ToolCalls = response.ToolCalls,
                    Done = true,
                    CompletionTokens = response.CompletionTokens
                };
            }

            yield break;
        }

        await using var enumerator = _provider.StreamAsync(request, cancellationToken).GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            AiStreamChunk chunk;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    yield break;
                }
                chunk = enumerator.Current;
            }
            catch (AiProviderException ex)
            {
                outcome.Error = ex;
                yield break;
            }

            yield return chunk;
        }
    }

    // ==========================================
    // Output checks
    // ==========================================

    // Removes hidden reasoning blocks some models emit, trims, and caps length.
    public static string CleanReply(string text)
    {
        text = ThinkBlockRegex().Replace(text, "").Trim();
        return text.Length <= MaxReplyLength ? text : text[..MaxReplyLength].TrimEnd() + "…";
    }

    [GeneratedRegex(@"<think>.*?(</think>|$)", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlockRegex();

    public static AiMessageResponse ToDto(AiMessage message) => new()
    {
        MessageId = message.MessageId,
        Role = message.Role,
        Content = message.Content,
        CreatedAt = message.CreatedAt
    };

    public static AiPendingActionResponse ToDto(AiPendingAction action) => new()
    {
        ActionId = action.Id,
        ActionType = action.ActionType,
        Description = action.Description,
        ExpiresAt = action.ExpiresAt
    };
}
