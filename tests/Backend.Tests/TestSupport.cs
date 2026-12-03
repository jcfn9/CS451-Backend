using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Backend.Data;
using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Backend.Tests;

// Starts the real backend against a throwaway SQLite file, with the Mock AI
// provider by default. Each factory gets its own database.
public class AiWebFactory : WebApplicationFactory<Program>
{
    public const string JwtKey = "test-signing-key-that-is-long-enough-for-hmac-sha256!!";
    public const string JwtIssuer = "tests";
    public const string JwtAudience = "tests";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"ai-tests-{Guid.NewGuid():N}.db");
    private readonly Dictionary<string, string?> _settings;

    public AiWebFactory(Dictionary<string, string?>? settings = null)
    {
        CreateBaseSchema(_dbPath);

        _settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = $"Data Source={_dbPath}",
            ["Jwt:Key"] = JwtKey,
            ["Jwt:Issuer"] = JwtIssuer,
            ["Jwt:Audience"] = JwtAudience,
            ["Ai:Provider"] = "Mock",
            ["Ai:MockStreamDelayMilliseconds"] = "0",
            ["Ai:RequestsPerMinute"] = "1000",
        };

        foreach (var (key, value) in settings ?? new())
        {
            _settings[key] = value;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }
    }

    private static void CreateBaseSchema(string path)
    {
        string sql = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestSchema.sql"));
        using var connection = new SqliteConnection($"Data Source={path}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task WithDbAsync(Func<AppDbContext, Task> action) =>
        WithDbAsync(async db => { await action(db); return true; });

    // Creates a user with a password row and returns its id.
    public Task<long> CreateUserAsync(string username) => WithDbAsync(async db =>
    {
        var user = new User
        {
            FirstName = username,
            LastName = "Test",
            Username = username,
            Email = $"{username}@example.test",
            DateCreated = "2026-01-01 00:00:00"
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        db.Passwords.Add(new Password { UserId = user.UserId, PasswordHash = "hash-" + username, DateCreated = "2026-01-01" });
        await db.SaveChangesAsync();
        return user.UserId;
    });

    // A JWT the backend accepts for this user (same claims AuthController issues).
    public string CreateToken(long userId)
    {
        var security = Services.GetRequiredService<SessionSecurityService>();
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new Claim(SessionSecurityService.PasswordStateClaim,
                security.CreatePasswordState(userId, WithDbAsync(db =>
                    db.Passwords.Where(p => p.UserId == userId).Select(p => p.PasswordHash).SingleAsync()).Result))
        };

        var token = new JwtSecurityToken(
            JwtIssuer, JwtAudience, claims,
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey)), SecurityAlgorithms.HmacSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public HttpClient CreateClientFor(long userId)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", CreateToken(userId));
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}

// Records requests and replies with whatever the test sets up.
public class FakeHttpHandler : HttpMessageHandler
{
    public List<(HttpMethod Method, string Path, string Body)> Requests { get; } = new();

    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Respond { get; set; } =
        _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath, body));
        // Like a real server connection, give up when the request is cancelled.
        return await Respond(request).WaitAsync(cancellationToken);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
