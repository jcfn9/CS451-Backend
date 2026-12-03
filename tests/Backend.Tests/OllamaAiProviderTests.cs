using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Backend.Services.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Backend.Tests;

// The Ollama client against a fake HTTP server: no Ollama install needed.
public class OllamaAiProviderTests
{
    private static (OllamaAiProvider Provider, FakeHttpHandler Handler) Create(Action<OllamaOptions>? configure = null)
    {
        var options = new OllamaOptions { Model = "qwen2.5:3b", TimeoutSeconds = 5 };
        configure?.Invoke(options);
        var handler = new FakeHttpHandler();
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:11434/") };
        return (new OllamaAiProvider(http, Options.Create(options), NullLogger<OllamaAiProvider>.Instance), handler);
    }

    private static AiRequest SimpleRequest() => new()
    {
        Messages = { AiChatMessage.System("sys"), AiChatMessage.User("hi") }
    };

    [Fact]
    public async Task Generate_sends_chat_request_and_reads_reply()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(FakeHttpHandler.Json("""
            {"model":"qwen2.5:3b","message":{"role":"assistant","content":"Hello!"},"done":true,"prompt_eval_count":12,"eval_count":3}
            """));

        var response = await provider.GenerateAsync(SimpleRequest(), CancellationToken.None);

        Assert.Equal("Hello!", response.Content);
        Assert.Equal(3, response.CompletionTokens);
        var (method, path, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, method);
        Assert.Equal("/api/chat", path);
        var json = JsonNode.Parse(body)!;
        Assert.Equal("qwen2.5:3b", json["model"]!.GetValue<string>());
        Assert.False(json["stream"]!.GetValue<bool>());
        Assert.Equal("5m", json["keep_alive"]!.GetValue<string>());
        Assert.Equal(2, json["messages"]!.AsArray().Count);
        Assert.Null(json["tools"]);
    }

    [Fact]
    public async Task Generate_sends_tools_and_parses_tool_calls()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(FakeHttpHandler.Json("""
            {"message":{"role":"assistant","content":"","tool_calls":[
              {"function":{"name":"get_transaction_history","arguments":{"month":"2026-10","limit":5}}},
              {"function":{"name":"get_budget_status","arguments":"{}"}}]},"done":true}
            """));

        var request = SimpleRequest();
        request.Tools.Add(new AiToolDefinition { Name = "get_budget_status", Description = "d", Parameters = new JsonObject { ["type"] = "object" } });

        var response = await provider.GenerateAsync(request, CancellationToken.None);

        Assert.Equal(2, response.ToolCalls.Count);
        Assert.Equal("get_transaction_history", response.ToolCalls[0].Name);
        Assert.Equal("2026-10", response.ToolCalls[0].Arguments["month"]!.GetValue<string>());
        Assert.Empty(response.ToolCalls[1].Arguments);

        var sentTools = JsonNode.Parse(handler.Requests[0].Body)!["tools"]!.AsArray();
        Assert.Equal("function", sentTools[0]!["type"]!.GetValue<string>());
        Assert.Equal("get_budget_status", sentTools[0]!["function"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public async Task Generate_sends_tool_results_and_json_format()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(FakeHttpHandler.Json("""{"message":{"content":"{}"},"done":true}"""));

        var request = SimpleRequest();
        request.Messages.Add(AiChatMessage.Assistant("", new() { new AiToolCall { Name = "get_budget_status" } }));
        request.Messages.Add(AiChatMessage.ToolResult("get_budget_status", "{\"hasBudget\":false}"));
        request.ResponseFormat = JsonValue.Create("json");

        await provider.GenerateAsync(request, CancellationToken.None);

        var body = JsonNode.Parse(handler.Requests[0].Body)!;
        var messages = body["messages"]!.AsArray();
        Assert.Equal("get_budget_status", messages[2]!["tool_calls"]![0]!["function"]!["name"]!.GetValue<string>());
        Assert.Equal("tool", messages[3]!["role"]!.GetValue<string>());
        Assert.Equal("get_budget_status", messages[3]!["tool_name"]!.GetValue<string>());
        Assert.Equal("json", body["format"]!.GetValue<string>());
    }

    [Fact]
    public async Task Stream_yields_deltas_then_done()
    {
        var (provider, handler) = Create();
        string ndjson = string.Join("\n",
            """{"message":{"role":"assistant","content":"Hel"},"done":false}""",
            """{"message":{"role":"assistant","content":"lo"},"done":false}""",
            """{"message":{"role":"assistant","content":""},"done":true,"eval_count":2}""") + "\n";
        handler.Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson")
        });

        var chunks = new List<AiStreamChunk>();
        await foreach (var chunk in provider.StreamAsync(SimpleRequest(), CancellationToken.None))
        {
            chunks.Add(chunk);
        }

        Assert.Equal("Hello", string.Concat(chunks.Select(c => c.ContentDelta)));
        Assert.True(chunks[^1].Done);
        Assert.Equal(2, chunks[^1].CompletionTokens);
        Assert.True(JsonNode.Parse(handler.Requests[0].Body)!["stream"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Stream_error_line_becomes_provider_exception()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"error\":\"model runner crashed\"}\n")
        });

        var ex = await Assert.ThrowsAsync<AiProviderException>(async () =>
        {
            await foreach (var _ in provider.StreamAsync(SimpleRequest(), CancellationToken.None)) { }
        });
        Assert.Equal(AiProviderErrorKind.Failed, ex.Kind);
    }

    [Fact]
    public async Task Missing_model_is_reported_as_ModelNotFound()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(FakeHttpHandler.Json(
            """{"error":"model 'qwen2.5:3b' not found"}""", HttpStatusCode.NotFound));

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => provider.GenerateAsync(SimpleRequest(), CancellationToken.None));
        Assert.Equal(AiProviderErrorKind.ModelNotFound, ex.Kind);
        Assert.Contains("install-model.sh", ex.Message);
        Assert.DoesNotContain("11434", ex.UserMessage);
    }

    [Fact]
    public async Task Connection_failure_is_reported_as_Unavailable()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => throw new HttpRequestException("Connection refused");

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => provider.GenerateAsync(SimpleRequest(), CancellationToken.None));
        Assert.Equal(AiProviderErrorKind.Unavailable, ex.Kind);
    }

    [Fact]
    public async Task Slow_server_is_reported_as_Timeout()
    {
        var (provider, handler) = Create(o => o.TimeoutSeconds = 1);
        handler.Respond = _ => Task.Delay(TimeSpan.FromSeconds(10)).ContinueWith(_ => FakeHttpHandler.Json("{}"));

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => provider.GenerateAsync(SimpleRequest(), CancellationToken.None));
        Assert.Equal(AiProviderErrorKind.Timeout, ex.Kind);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_an_AI_failure()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.Delay(TimeSpan.FromSeconds(10)).ContinueWith(_ => FakeHttpHandler.Json("{}"));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.GenerateAsync(SimpleRequest(), cts.Token));
    }

    [Fact]
    public async Task Disabled_provider_does_not_call_the_server()
    {
        var (provider, handler) = Create(o => o.Enabled = false);

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => provider.GenerateAsync(SimpleRequest(), CancellationToken.None));
        Assert.Equal(AiProviderErrorKind.Disabled, ex.Kind);
        Assert.Empty(handler.Requests);

        var status = await provider.GetStatusAsync(CancellationToken.None);
        Assert.False(status.Enabled);
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("""{"models":[{"name":"qwen2.5:3b"},{"name":"llama3.2:3b"}]}""", true)]
    [InlineData("""{"models":[{"name":"llama3.2:3b"}]}""", false)]
    [InlineData("""{"models":[]}""", false)]
    public async Task Status_checks_that_the_configured_model_is_installed(string tags, bool expected)
    {
        var (provider, handler) = Create();
        handler.Respond = _ => Task.FromResult(FakeHttpHandler.Json(tags));

        var status = await provider.GetStatusAsync(CancellationToken.None);

        Assert.True(status.Available);
        Assert.Equal(expected, status.ModelAvailable);
        Assert.Equal(expected, await provider.IsAvailableAsync(CancellationToken.None));
        Assert.Equal("/api/tags", handler.Requests[0].Path);
    }

    [Fact]
    public async Task Status_when_server_is_down_says_unavailable_without_internal_details()
    {
        var (provider, handler) = Create();
        handler.Respond = _ => throw new HttpRequestException("Connection refused (127.0.0.1:11434)");

        var status = await provider.GetStatusAsync(CancellationToken.None);

        Assert.False(status.Available);
        Assert.DoesNotContain("11434", status.Message);
        Assert.DoesNotContain("127.0.0.1", status.Message);
    }

    [Theory]
    [InlineData("qwen2.5:3b", "qwen2.5:3b", true)]
    [InlineData("llama3.2:latest", "llama3.2", true)]
    [InlineData("llama3.2:1b", "llama3.2", false)]
    [InlineData("gemma3:4b", "qwen2.5:3b", false)]
    public void Model_name_matching(string installed, string configured, bool expected)
    {
        Assert.Equal(expected, OllamaAiProvider.ModelNameMatches(installed, configured));
    }
}
