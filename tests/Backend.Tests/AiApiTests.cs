using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace Backend.Tests;

// End-to-end through HTTP with the Mock provider and a temporary database.
public class AiApiTests : IClassFixture<AiApiTests.Fixture>
{
    public class Fixture : IAsyncLifetime
    {
        public AiWebFactory Factory { get; } = new();
        public long Alice { get; private set; }
        public long Bob { get; private set; }

        public async Task InitializeAsync()
        {
            Alice = await Factory.CreateUserAsync("alice");
            Bob = await Factory.CreateUserAsync("bob");

            await Factory.WithDbAsync(async db =>
            {
                db.UserIncome.Add(new UserIncome { UserId = Alice, Name = "Salary", AmountMonthlyCents = 321_000 });
                db.UserExpenses.Add(new UserExpense { UserId = Alice, Name = "Rent", AmountMonthlyCents = 120_000 });
                db.UserIncome.Add(new UserIncome { UserId = Bob, Name = "Salary", AmountMonthlyCents = 987_600 });
                db.EmergencyFunds.Add(new EmergencyFund { UserId = Bob, AmountCents = 50_000, GoalNumberCents = 100_000 });
                await db.SaveChangesAsync();
            });
        }

        public Task DisposeAsync()
        {
            Factory.Dispose();
            return Task.CompletedTask;
        }
    }

    private readonly Fixture _f;

    public AiApiTests(Fixture fixture) => _f = fixture;

    private static async Task<JsonObject> ReadJson(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>())!;

    private async Task<JsonObject> Chat(HttpClient client, string message, long? conversationId = null)
    {
        var response = await client.PostAsJsonAsync("/api/ai/chat", new { message, conversationId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJson(response);
    }

    [Theory]
    [InlineData("GET", "/api/ai/status")]
    [InlineData("GET", "/api/ai/capabilities")]
    [InlineData("GET", "/api/ai/conversations")]
    [InlineData("POST", "/api/ai/chat")]
    [InlineData("POST", "/api/ai/chat/stream")]
    public async Task Endpoints_require_sign_in(string method, string url)
    {
        var client = _f.Factory.CreateClient();
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (method == "POST") request.Content = JsonContent.Create(new { message = "hi" });

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Status_reports_mock_mode_with_suggestions()
    {
        var status = await ReadJson(await _f.Factory.CreateClientFor(_f.Alice).GetAsync("/api/ai/status"));

        Assert.True(status["available"]!.GetValue<bool>());
        Assert.True(status["isMock"]!.GetValue<bool>());
        Assert.NotEmpty(status["suggestedQuestions"]!.AsArray());
    }

    [Fact]
    public async Task Capabilities_list_only_real_features()
    {
        var capabilities = (await _f.Factory.CreateClientFor(_f.Alice).GetFromJsonAsync<JsonArray>("/api/ai/capabilities"))!;

        Assert.Contains(capabilities, c => c!["page"]?.GetValue<string>() == "/budget");
        Assert.Contains(capabilities, c => c!["requiresConfirmation"]!.GetValue<bool>());
        Assert.DoesNotContain(capabilities, c => c!["name"]!.GetValue<string>().Contains("categor", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Budget_question_uses_only_the_signed_in_users_data()
    {
        var alice = await Chat(_f.Factory.CreateClientFor(_f.Alice), "How is my budget looking?");
        var bob = await Chat(_f.Factory.CreateClientFor(_f.Bob), "How is my budget looking?");

        string aliceReply = alice["message"]!["content"]!.GetValue<string>();
        string bobReply = bob["message"]!["content"]!.GetValue<string>();

        Assert.Contains("$3,210.00", aliceReply);
        Assert.DoesNotContain("$9,876.00", aliceReply);
        Assert.Contains("$9,876.00", bobReply);
        Assert.DoesNotContain("$3,210.00", bobReply);
        Assert.Contains("get_budget_status", alice["toolsUsed"]!.AsArray().Select(t => t!.GetValue<string>()));
    }

    [Fact]
    public async Task Conversations_are_private_to_their_owner()
    {
        var aliceClient = _f.Factory.CreateClientFor(_f.Alice);
        var bobClient = _f.Factory.CreateClientFor(_f.Bob);

        var first = await Chat(aliceClient, "What are my biggest expenses?");
        long id = first["conversationId"]!.GetValue<long>();

        Assert.Equal(HttpStatusCode.NotFound, (await bobClient.GetAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bobClient.DeleteAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bobClient.PostAsJsonAsync("/api/ai/chat", new { message = "and my savings?", conversationId = id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bobClient.PostAsJsonAsync("/api/ai/chat/stream", new { message = "and my savings?", conversationId = id })).StatusCode);

        var bobList = (await bobClient.GetFromJsonAsync<JsonArray>("/api/ai/conversations"))!;
        Assert.DoesNotContain(bobList, c => c!["conversationId"]!.GetValue<long>() == id);

        // Alice's conversation is intact and still only has her two messages.
        var conversation = await ReadJson(await aliceClient.GetAsync($"/api/ai/conversations/{id}"));
        Assert.Equal(2, conversation["messages"]!.AsArray().Count);
    }

    [Fact]
    public async Task Conversations_can_be_continued_listed_and_deleted()
    {
        var client = _f.Factory.CreateClientFor(_f.Alice);

        var first = await Chat(client, "How is my budget?");
        long id = first["conversationId"]!.GetValue<long>();
        var second = await Chat(client, "What are my biggest expenses?", id);
        Assert.Equal(id, second["conversationId"]!.GetValue<long>());

        var conversation = await ReadJson(await client.GetAsync($"/api/ai/conversations/{id}"));
        var roles = conversation["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "user", "assistant", "user", "assistant" }, roles);
        Assert.Equal("How is my budget?", conversation["title"]!.GetValue<string>());

        var list = (await client.GetFromJsonAsync<JsonArray>("/api/ai/conversations"))!;
        Assert.Contains(list, c => c!["conversationId"]!.GetValue<long>() == id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/ai/conversations/{id}")).StatusCode);
        Assert.Equal(0, await _f.Factory.WithDbAsync(db => db.AiMessages.CountAsync(m => m.ConversationId == id)));
    }

    [Fact]
    public async Task Tool_results_are_not_stored_in_the_conversation()
    {
        var client = _f.Factory.CreateClientFor(_f.Alice);
        var reply = await Chat(client, "How is my budget?");
        long id = reply["conversationId"]!.GetValue<long>();

        var stored = await _f.Factory.WithDbAsync(db => db.AiMessages.Where(m => m.ConversationId == id).ToListAsync());

        Assert.All(stored, m => Assert.DoesNotContain("totalMonthlyIncome", m.Content));
        Assert.All(stored, m => Assert.Contains(m.Role, new[] { "user", "assistant" }));
    }

    [Fact]
    public async Task Streaming_sends_server_sent_events()
    {
        var client = _f.Factory.CreateClientFor(_f.Alice);

        var response = await client.PostAsJsonAsync("/api/ai/chat/stream", new { message = "How is my budget?" });
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType!.MediaType);

        var events = body.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(block => block.Split('\n'))
            .Select(lines => (Name: lines[0]["event: ".Length..], Data: JsonNode.Parse(lines[1]["data: ".Length..])!))
            .ToList();

        Assert.Equal("conversation", events[0].Name);
        Assert.Contains(events, e => e.Name == "tool" && e.Data["tool"]!.GetValue<string>() == "get_budget_status");
        Assert.True(events.Count(e => e.Name == "delta") > 1);
        Assert.Equal("done", events[^1].Name);

        string streamed = string.Concat(events.Where(e => e.Name == "delta").Select(e => e.Data["text"]!.GetValue<string>()));
        Assert.Equal(events[^1].Data["message"]!["content"]!.GetValue<string>(), streamed.Trim());
    }

    [Fact]
    public async Task Proposed_changes_need_the_owners_confirmation()
    {
        var aliceClient = _f.Factory.CreateClientFor(_f.Alice);
        var bobClient = _f.Factory.CreateClientFor(_f.Bob);

        var reply = await Chat(aliceClient, "Please set a monthly goal of $250");
        var action = Assert.Single(reply["pendingActions"]!.AsArray())!;
        string actionId = action["actionId"]!.GetValue<string>();

        Assert.Contains("$250.00", action["description"]!.GetValue<string>());
        Assert.Contains("Confirm", reply["message"]!["content"]!.GetValue<string>());
        Assert.Equal(0, await GoalCount(_f.Alice));

        // Someone else can't confirm it.
        Assert.Equal(HttpStatusCode.NotFound, (await bobClient.PostAsync($"/api/ai/actions/{actionId}/confirm", null)).StatusCode);
        Assert.Equal(0, await GoalCount(_f.Alice));
        Assert.Equal(0, await GoalCount(_f.Bob));

        var confirm = await aliceClient.PostAsync($"/api/ai/actions/{actionId}/confirm", null);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Equal(1, await GoalCount(_f.Alice));
        Assert.Equal(25_000, await _f.Factory.WithDbAsync(db => db.MonthlyGoals.Where(g => g.UserId == _f.Alice).Select(g => g.AmountCents).SingleAsync()));

        // Single use.
        Assert.Equal(HttpStatusCode.NotFound, (await aliceClient.PostAsync($"/api/ai/actions/{actionId}/confirm", null)).StatusCode);
        Assert.Equal(1, await GoalCount(_f.Alice));

        // The outcome is recorded in the conversation.
        long id = reply["conversationId"]!.GetValue<long>();
        var conversation = await ReadJson(await aliceClient.GetAsync($"/api/ai/conversations/{id}"));
        Assert.StartsWith("Done:", conversation["messages"]!.AsArray()[^1]!["content"]!.GetValue<string>());

        await _f.Factory.WithDbAsync(db => db.MonthlyGoals.Where(g => g.UserId == _f.Alice).ExecuteDeleteAsync());
    }

    [Fact]
    public async Task Cancelled_changes_are_not_saved()
    {
        var client = _f.Factory.CreateClientFor(_f.Bob);
        var reply = await Chat(client, "Add a monthly savings goal of 40 dollars");
        string actionId = reply["pendingActions"]![0]!["actionId"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/ai/actions/{actionId}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/ai/actions/{actionId}/confirm", null)).StatusCode);
        Assert.Equal(0, await GoalCount(_f.Bob));
    }

    [Fact]
    public async Task Confirmed_changes_still_follow_the_sites_rules()
    {
        // Bob hasn't reached his emergency savings goal, so wishlists are locked.
        var client = _f.Factory.CreateClientFor(_f.Bob);
        var reply = await Chat(client, "Create a wishlist called Garage tools");
        string actionId = reply["pendingActions"]![0]!["actionId"]!.GetValue<string>();

        var confirm = await client.PostAsync($"/api/ai/actions/{actionId}/confirm", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, confirm.StatusCode);
        Assert.Contains("emergency savings goal", (await ReadJson(confirm))["message"]!.GetValue<string>());
        Assert.Equal(0, await _f.Factory.WithDbAsync(db => db.Wishlists.CountAsync(w => w.UserId == _f.Bob)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Empty_messages_are_rejected(string message)
    {
        var response = await _f.Factory.CreateClientFor(_f.Alice).PostAsJsonAsync("/api/ai/chat", new { message });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Overlong_messages_are_rejected()
    {
        var response = await _f.Factory.CreateClientFor(_f.Alice)
            .PostAsJsonAsync("/api/ai/chat", new { message = new string('a', 2001) });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Provider_failures_return_friendly_errors()
    {
        var client = _f.Factory.CreateClientFor(_f.Alice);

        var timeout = await client.PostAsJsonAsync("/api/ai/chat", new { message = "budget [mock:timeout]" });
        Assert.Equal(HttpStatusCode.GatewayTimeout, timeout.StatusCode);

        var down = await client.PostAsJsonAsync("/api/ai/chat", new { message = "budget [mock:unavailable]" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        Assert.Contains("temporarily unavailable", (await ReadJson(down))["message"]!.GetValue<string>());

        var stream = await client.PostAsJsonAsync("/api/ai/chat/stream", new { message = "budget [mock:unavailable]" });
        Assert.Contains("event: error", await stream.Content.ReadAsStringAsync());
    }

    private Task<int> GoalCount(long userId) =>
        _f.Factory.WithDbAsync(db => db.MonthlyGoals.CountAsync(g => g.UserId == userId));
}

// Ollama configured but not running: the AI reports itself unavailable and
// the rest of the site keeps working.
public class OllamaUnavailableTests : IDisposable
{
    private readonly AiWebFactory _factory = new(new()
    {
        ["Ai:Provider"] = "Ollama",
        // Nothing listens on port 1.
        ["Ollama:BaseUrl"] = "http://127.0.0.1:1",
        ["Ollama:TimeoutSeconds"] = "5"
    });

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Site_and_status_keep_working_when_Ollama_is_down()
    {
        long user = await _factory.CreateUserAsync("carol");
        var client = _factory.CreateClientFor(user);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/dashboard")).StatusCode);

        var status = (await client.GetFromJsonAsync<JsonObject>("/api/ai/status"))!;
        Assert.False(status["available"]!.GetValue<bool>());
        Assert.Equal("Ollama", status["provider"]!.GetValue<string>());
        Assert.DoesNotContain("127.0.0.1", status.ToJsonString());

        var chat = await client.PostAsJsonAsync("/api/ai/chat", new { message = "How is my budget?" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, chat.StatusCode);
        string body = await chat.Content.ReadAsStringAsync();
        Assert.Contains("temporarily unavailable", body);
        Assert.DoesNotContain("127.0.0.1", body);
    }
}
