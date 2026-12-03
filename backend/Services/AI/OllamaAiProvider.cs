using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

// Talks to Ollama's HTTP API (https://docs.ollama.com/api).
// Only the backend calls this; the Ollama URL is never sent to the browser.
public class OllamaAiProvider : IAiProvider
{
    private readonly HttpClient _http;
    private readonly OllamaOptions _options;
    private readonly ILogger<OllamaAiProvider> _logger;

    public OllamaAiProvider(
        HttpClient http,
        IOptions<OllamaOptions> options,
        ILogger<OllamaAiProvider> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;

        if (_http.BaseAddress is null)
        {
            _http.BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/') + "/");
        }

        // Timeouts are applied per request so they can be told apart
        // from the caller cancelling.
        _http.Timeout = Timeout.InfiniteTimeSpan;
    }

    public string Name => AiProviderNames.Ollama;

    // ==========================================
    // Non-streaming chat
    // ==========================================

    public async Task<AiResponse> GenerateAsync(
        AiRequest request,
        CancellationToken cancellationToken)
    {
        EnsureEnabled();

        using var timeout = CreateTimeout(cancellationToken);

        try
        {
            using var response = await _http.PostAsJsonAsync(
                "api/chat",
                BuildChatBody(request, stream: false),
                AiJson.Options,
                timeout.Token);

            await ThrowIfFailedAsync(response, timeout.Token);

            var body = await response.Content.ReadFromJsonAsync<JsonObject>(
                AiJson.Options,
                timeout.Token)
                ?? throw new AiProviderException(
                    AiProviderErrorKind.InvalidResponse,
                    "Ollama returned an empty response.");

            ThrowIfErrorBody(body);

            var message = body["message"] as JsonObject;

            return new AiResponse
            {
                Content = message?["content"]?.GetValue<string>() ?? "",
                ToolCalls = ParseToolCalls(message?["tool_calls"]),
                Model = body["model"]?.GetValue<string>() ?? _options.Model,
                PromptTokens = ReadInt(body, "prompt_eval_count"),
                CompletionTokens = ReadInt(body, "eval_count")
            };
        }
        catch (Exception ex) when (ShouldTranslate(ex, cancellationToken))
        {
            throw Translate(ex, cancellationToken);
        }
    }

    // ==========================================
    // Streaming chat (newline-delimited JSON)
    // ==========================================

    public async IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiRequest request,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        EnsureEnabled();

        using var timeout = CreateTimeout(cancellationToken);

        HttpResponseMessage response;
        StreamReader reader;

        try
        {
            var httpRequest = new HttpRequestMessage(HttpMethod.Post, "api/chat")
            {
                Content = JsonContent.Create(
                    BuildChatBody(request, stream: true),
                    options: AiJson.Options)
            };

            response = await _http.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                timeout.Token);

            await ThrowIfFailedAsync(response, timeout.Token);

            reader = new StreamReader(
                await response.Content.ReadAsStreamAsync(timeout.Token),
                Encoding.UTF8);
        }
        catch (Exception ex) when (ShouldTranslate(ex, cancellationToken))
        {
            throw Translate(ex, cancellationToken);
        }

        using (response)
        using (reader)
        {
            while (true)
            {
                AiStreamChunk? chunk;

                try
                {
                    string? line = await reader.ReadLineAsync(timeout.Token);

                    if (line is null)
                    {
                        yield break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    chunk = ParseStreamLine(line);
                }
                catch (Exception ex) when (ShouldTranslate(ex, cancellationToken))
                {
                    throw Translate(ex, cancellationToken);
                }

                yield return chunk;

                if (chunk.Done)
                {
                    yield break;
                }
            }
        }
    }

    // ==========================================
    // Availability
    // ==========================================

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        var status = await GetStatusAsync(cancellationToken);
        return status.Available && status.ModelAvailable;
    }

    public async Task<AiProviderStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var status = new AiProviderStatus
        {
            Provider = Name,
            Enabled = _options.Enabled,
            Model = _options.Model
        };

        if (!_options.Enabled)
        {
            status.Message = "The AI assistant is turned off.";
            return status;
        }

        try
        {
            // A short timeout: status checks should never hang the page.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));

            var tags = await _http.GetFromJsonAsync<JsonObject>(
                "api/tags",
                AiJson.Options,
                timeout.Token);

            status.Available = true;
            status.ModelAvailable = (tags?["models"] as JsonArray ?? new JsonArray())
                .Select(m => m?["name"]?.GetValue<string>())
                .Any(name => ModelNameMatches(name, _options.Model));

            status.Message = status.ModelAvailable
                ? "The AI assistant is ready."
                : "The AI assistant is being set up. Please try again later.";

            if (!status.ModelAvailable)
            {
                _logger.LogWarning(
                    "Ollama is running but model {Model} is not installed.",
                    _options.Model);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Ollama status check failed: {Error}", ex.GetType().Name);
            status.Message = "The AI assistant is temporarily unavailable.";
        }

        return status;
    }

    // ==========================================
    // Request building
    // ==========================================

    private JsonObject BuildChatBody(AiRequest request, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["stream"] = stream,
            ["keep_alive"] = _options.KeepAlive,
            ["options"] = new JsonObject
            {
                ["temperature"] = _options.Temperature,
                ["num_ctx"] = _options.ContextLength
            },
            ["messages"] = new JsonArray(request.Messages.Select(ToOllamaMessage).ToArray())
        };

        if (request.Tools.Count > 0)
        {
            body["tools"] = new JsonArray(request.Tools.Select(tool => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = tool.Parameters.DeepClone()
                }
            }).ToArray());
        }

        if (request.ResponseFormat is not null)
        {
            body["format"] = request.ResponseFormat.DeepClone();
        }

        return body;
    }

    private static JsonNode ToOllamaMessage(AiChatMessage message)
    {
        var node = new JsonObject
        {
            ["role"] = message.Role,
            ["content"] = message.Content
        };

        if (message.ToolCalls is { Count: > 0 })
        {
            node["tool_calls"] = new JsonArray(message.ToolCalls.Select(call => (JsonNode)new JsonObject
            {
                ["function"] = new JsonObject
                {
                    ["name"] = call.Name,
                    ["arguments"] = call.Arguments.DeepClone()
                }
            }).ToArray());
        }

        if (message.ToolName is not null)
        {
            node["tool_name"] = message.ToolName;
        }

        return node;
    }

    // ==========================================
    // Response parsing
    // ==========================================

    private AiStreamChunk ParseStreamLine(string line)
    {
        JsonObject body;

        try
        {
            body = JsonNode.Parse(line) as JsonObject
                ?? throw new JsonException("Not an object");
        }
        catch (JsonException ex)
        {
            throw new AiProviderException(
                AiProviderErrorKind.InvalidResponse,
                "Ollama sent an unreadable stream line.",
                ex);
        }

        ThrowIfErrorBody(body);

        var message = body["message"] as JsonObject;
        bool done = body["done"]?.GetValue<bool>() ?? false;

        return new AiStreamChunk
        {
            ContentDelta = message?["content"]?.GetValue<string>() ?? "",
            ToolCalls = ParseToolCalls(message?["tool_calls"]),
            Done = done,
            PromptTokens = done ? ReadInt(body, "prompt_eval_count") : null,
            CompletionTokens = done ? ReadInt(body, "eval_count") : null
        };
    }

    internal static List<AiToolCall> ParseToolCalls(JsonNode? node)
    {
        var calls = new List<AiToolCall>();

        if (node is not JsonArray array)
        {
            return calls;
        }

        foreach (var item in array)
        {
            var function = item?["function"];
            string? name = function?["name"]?.GetValue<string>();

            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            // Ollama sends arguments as an object; some models send a string.
            JsonObject arguments = function?["arguments"] switch
            {
                JsonObject obj => (JsonObject)obj.DeepClone(),
                JsonValue value when value.TryGetValue<string>(out var text) => TryParseObject(text),
                _ => new JsonObject()
            };

            calls.Add(new AiToolCall { Name = name, Arguments = arguments });
        }

        return calls;
    }

    private static JsonObject TryParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }
        catch (JsonException)
        {
            return new JsonObject();
        }
    }

    private static int? ReadInt(JsonObject body, string name) =>
        body[name] is JsonValue value && value.TryGetValue<int>(out int result) ? result : null;

    internal static bool ModelNameMatches(string? installed, string configured)
    {
        if (string.IsNullOrWhiteSpace(installed))
        {
            return false;
        }

        return string.Equals(installed, configured, StringComparison.OrdinalIgnoreCase) ||
               (!configured.Contains(':') &&
                string.Equals(installed, configured + ":latest", StringComparison.OrdinalIgnoreCase));
    }

    // ==========================================
    // Error handling
    // ==========================================

    private void EnsureEnabled()
    {
        if (!_options.Enabled)
        {
            throw new AiProviderException(
                AiProviderErrorKind.Disabled,
                "Ollama provider is disabled in configuration.");
        }
    }

    private CancellationTokenSource CreateTimeout(CancellationToken cancellationToken)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));
        return source;
    }

    private async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        string error = "";

        try
        {
            var body = await response.Content.ReadFromJsonAsync<JsonObject>(AiJson.Options, token);
            error = body?["error"]?.GetValue<string>() ?? "";
        }
        catch (Exception)
        {
            // The body is only used for diagnosis.
        }

        if (response.StatusCode == HttpStatusCode.NotFound &&
            (error.Contains("not found", StringComparison.OrdinalIgnoreCase) || error.Length == 0))
        {
            throw new AiProviderException(
                AiProviderErrorKind.ModelNotFound,
                $"Ollama model '{_options.Model}' is not installed. Run deployment/ollama/install-model.sh.");
        }

        throw new AiProviderException(
            response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway
                ? AiProviderErrorKind.Unavailable
                : AiProviderErrorKind.Failed,
            $"Ollama returned HTTP {(int)response.StatusCode}: {Truncate(error, 200)}");
    }

    private void ThrowIfErrorBody(JsonObject body)
    {
        string? error = body["error"]?.GetValue<string>();

        if (error is null)
        {
            return;
        }

        throw new AiProviderException(
            error.Contains("not found", StringComparison.OrdinalIgnoreCase)
                ? AiProviderErrorKind.ModelNotFound
                : AiProviderErrorKind.Failed,
            $"Ollama reported an error: {Truncate(error, 200)}");
    }

    // Provider errors pass through untouched, and so does the caller cancelling
    // (e.g. the browser disconnecting), which is not an AI failure.
    private static bool ShouldTranslate(Exception ex, CancellationToken callerToken) =>
        ex is not AiProviderException &&
        !(ex is OperationCanceledException && callerToken.IsCancellationRequested);

    private AiProviderException Translate(Exception ex, CancellationToken callerToken)
    {
        return ex switch
        {
            OperationCanceledException => new AiProviderException(
                AiProviderErrorKind.Timeout,
                $"Ollama did not answer within {_options.TimeoutSeconds} seconds.",
                ex),
            HttpRequestException => new AiProviderException(
                AiProviderErrorKind.Unavailable,
                "Could not connect to Ollama. Is it installed and running?",
                ex),
            JsonException or NotSupportedException => new AiProviderException(
                AiProviderErrorKind.InvalidResponse,
                "Ollama returned a response that could not be read.",
                ex),
            _ => new AiProviderException(
                AiProviderErrorKind.Failed,
                "Unexpected error while calling Ollama.",
                ex)
        };
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length] + "…";
}
