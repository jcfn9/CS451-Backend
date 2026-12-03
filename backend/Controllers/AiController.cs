using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Backend.DTOs;
using Backend.Services.AI;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Backend.Controllers;

// AI assistant endpoints. The browser only ever talks to these; the AI
// server (Ollama) is reached from the backend and never exposed.
[ApiController]
[Authorize]
[Route("api/ai")]
public class AiController : ControllerBase
{
    private const int MaxRequestBytes = 16 * 1024;

    private readonly IAiOrchestrator _orchestrator;
    private readonly IAiConversationService _conversations;
    private readonly IAiActionService _actions;
    private readonly IAiProvider _provider;
    private readonly IAiPromptService _prompts;
    private readonly IAiCapabilityRegistry _capabilities;
    private readonly AiOptions _options;

    public AiController(
        IAiOrchestrator orchestrator,
        IAiConversationService conversations,
        IAiActionService actions,
        IAiProvider provider,
        IAiPromptService prompts,
        IAiCapabilityRegistry capabilities,
        IOptions<AiOptions> options)
    {
        _orchestrator = orchestrator;
        _conversations = conversations;
        _actions = actions;
        _provider = provider;
        _prompts = prompts;
        _capabilities = capabilities;
        _options = options.Value;
    }

    private bool TryGetUserId(out long userId)
    {
        return long.TryParse(User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out userId) && userId > 0;
    }

    // ==========================================
    // GET /api/ai/status
    // ==========================================

    [HttpGet("status")]
    public async Task<ActionResult<AiStatusResponse>> GetStatus(CancellationToken cancellationToken)
    {
        var status = await _provider.GetStatusAsync(cancellationToken);

        return Ok(new AiStatusResponse
        {
            Enabled = status.Enabled,
            Available = status.Available && status.ModelAvailable,
            Provider = status.Provider,
            Model = status.Model,
            ModelAvailable = status.ModelAvailable,
            IsMock = _provider.Name == AiProviderNames.Mock,
            Message = status.Message,
            SuggestedQuestions = _prompts.SuggestedQuestions.ToList()
        });
    }

    // ==========================================
    // GET /api/ai/capabilities
    // ==========================================

    [HttpGet("capabilities")]
    public ActionResult<List<AiCapabilityResponse>> GetCapabilities()
    {
        return Ok(_capabilities.GetAll().Select(c => new AiCapabilityResponse
        {
            Name = c.Name,
            Description = c.Description,
            Page = c.Page,
            ReadOnly = c.ReadOnly,
            RequiresConfirmation = c.RequiresConfirmation,
            AvailableInChat = c.AvailableInChat
        }).ToList());
    }

    // ==========================================
    // POST /api/ai/chat
    // ==========================================

    [HttpPost("chat")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<AiChatResponse>> Chat(AiChatRequest request, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var (message, problem) = ValidateMessage(request.Message);
        if (problem is not null)
        {
            return problem;
        }

        var conversation = await _orchestrator.GetOrCreateConversationAsync(
            userId, request.ConversationId, message, cancellationToken);

        if (conversation is null)
        {
            return NotFound(new { message = "Conversation not found." });
        }

        await foreach (var chatEvent in _orchestrator.RunAsync(
            userId, conversation, request.ConversationId is null, message, stream: false, cancellationToken))
        {
            switch (chatEvent)
            {
                case AiCompletedEvent completed:
                    return Ok(completed.Response);

                case AiFailedEvent failed:
                    return StatusCode(
                        failed.Code == nameof(AiProviderErrorKind.Timeout)
                            ? StatusCodes.Status504GatewayTimeout
                            : StatusCodes.Status503ServiceUnavailable,
                        new { message = failed.Message, code = failed.Code, conversationId = conversation.ConversationId });
            }
        }

        return StatusCode(StatusCodes.Status500InternalServerError, new { message = "The assistant did not answer." });
    }

    // ==========================================
    // POST /api/ai/chat/stream   (Server-Sent Events)
    //
    // Events, each "event: <name>\ndata: <json>\n\n":
    //   conversation {conversationId, title, isNew}
    //   tool         {tool}
    //   delta        {text}
    //   action       {actionId, actionType, description, expiresAt}
    //   done         (same body as POST /api/ai/chat)
    //   error        {code, message}
    // ==========================================

    [HttpPost("chat/stream")]
    [EnableRateLimiting("ai-chat")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task ChatStream(AiChatRequest request, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var (message, problem) = ValidateMessage(request.Message);
        if (problem is not null)
        {
            await problem.ExecuteResultAsync(ControllerContext);
            return;
        }

        var conversation = await _orchestrator.GetOrCreateConversationAsync(
            userId, request.ConversationId, message, cancellationToken);

        if (conversation is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            await Response.WriteAsJsonAsync(new { message = "Conversation not found." }, cancellationToken);
            return;
        }

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no";

        try
        {
            await foreach (var chatEvent in _orchestrator.RunAsync(
                userId, conversation, request.ConversationId is null, message, stream: true, cancellationToken))
            {
                (string name, object data) = chatEvent switch
                {
                    AiConversationStartedEvent e => ("conversation", (object)new { conversationId = e.ConversationId, title = e.Title, isNew = e.IsNew }),
                    AiToolUsedEvent e => ("tool", new { tool = e.Tool }),
                    AiTextDeltaEvent e => ("delta", new { text = e.Text }),
                    AiActionProposedEvent e => ("action", e.Action),
                    AiCompletedEvent e => ("done", e.Response),
                    AiFailedEvent e => ("error", new { code = e.Code, message = e.Message }),
                    _ => ("", new object())
                };

                if (name.Length > 0)
                {
                    await WriteEventAsync(name, data, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The browser went away; nothing to send.
        }
    }

    private async Task WriteEventAsync(string name, object data, CancellationToken cancellationToken)
    {
        string json = JsonSerializer.Serialize(data, JsonSerializerOptions.Web);
        await Response.WriteAsync($"event: {name}\ndata: {json}\n\n", cancellationToken);
        await Response.Body.FlushAsync(cancellationToken);
    }

    // ==========================================
    // Conversations
    // ==========================================

    [HttpGet("conversations")]
    public async Task<ActionResult<List<AiConversationSummaryResponse>>> ListConversations(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var conversations = await _conversations.ListAsync(userId, cancellationToken);

        return Ok(conversations.Select(c => new AiConversationSummaryResponse
        {
            ConversationId = c.ConversationId,
            Title = c.Title,
            CreatedAt = c.CreatedAt,
            UpdatedAt = c.UpdatedAt
        }).ToList());
    }

    [HttpGet("conversations/{conversationId:long}")]
    public async Task<ActionResult<AiConversationResponse>> GetConversation(long conversationId, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var conversation = await _conversations.GetAsync(userId, conversationId, includeMessages: true, cancellationToken);

        if (conversation is null)
        {
            return NotFound(new { message = "Conversation not found." });
        }

        return Ok(new AiConversationResponse
        {
            ConversationId = conversation.ConversationId,
            Title = conversation.Title,
            CreatedAt = conversation.CreatedAt,
            UpdatedAt = conversation.UpdatedAt,
            Messages = conversation.Messages.Select(AiOrchestrator.ToDto).ToList()
        });
    }

    [HttpDelete("conversations/{conversationId:long}")]
    public async Task<IActionResult> DeleteConversation(long conversationId, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        return await _conversations.DeleteAsync(userId, conversationId, cancellationToken)
            ? NoContent()
            : NotFound(new { message = "Conversation not found." });
    }

    // ==========================================
    // Confirming or cancelling a proposed change
    // ==========================================

    [HttpPost("actions/{actionId}/confirm")]
    [EnableRateLimiting("ai-chat")]
    public async Task<ActionResult<AiActionResultResponse>> ConfirmAction(string actionId, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var outcome = await _actions.ConfirmAsync(userId, actionId, cancellationToken);
        return await ActionResultAsync(userId, outcome, cancellationToken);
    }

    [HttpPost("actions/{actionId}/cancel")]
    public async Task<ActionResult<AiActionResultResponse>> CancelAction(string actionId, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var outcome = _actions.Cancel(userId, actionId);
        return await ActionResultAsync(userId, outcome, cancellationToken);
    }

    private async Task<ActionResult<AiActionResultResponse>> ActionResultAsync(
        long userId,
        AiActionOutcome outcome,
        CancellationToken cancellationToken)
    {
        if (outcome.Status == AiActionStatus.NotFound)
        {
            return NotFound(new { message = outcome.Message });
        }

        var response = new AiActionResultResponse
        {
            Status = outcome.Status == AiActionStatus.Completed ? "completed" : "rejected",
            Message = outcome.Message
        };

        // Record what happened in the chat so the model (and the user, when
        // they reopen the conversation) knows whether the change was made.
        if (outcome.ConversationId is { } conversationId &&
            await _conversations.GetAsync(userId, conversationId, includeMessages: false, cancellationToken) is { } conversation)
        {
            var note = await _conversations.AddMessageAsync(
                conversation, AiRoles.Assistant, outcome.Message, null, cancellationToken);
            response.ConversationMessage = AiOrchestrator.ToDto(note);
        }

        return outcome.Status == AiActionStatus.Completed
            ? Ok(response)
            : UnprocessableEntity(response);
    }

    // ==========================================
    // Input checks
    // ==========================================

    private (string Message, ActionResult? Problem) ValidateMessage(string? raw)
    {
        string message = (raw ?? "").Trim();

        if (message.Length == 0)
        {
            return ("", BadRequest(new { message = "Type a message first." }));
        }

        if (message.Length > _options.MaxMessageLength)
        {
            return ("", BadRequest(new { message = $"Messages can be at most {_options.MaxMessageLength} characters." }));
        }

        return (message, null);
    }
}
