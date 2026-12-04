using Backend.Data;
using Backend.Models;
using Backend.Services;
using Backend.Services.AI;

using Microsoft.AspNetCore.HttpOverrides;
using System.Net;


using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;

using Microsoft.IdentityModel.Tokens;

using System.IdentityModel.Tokens.Jwt;
using System.Threading.RateLimiting;
using System.Text;

var builder = WebApplication.CreateBuilder(args);
// ==========================================
// Reverse proxy configuration
// ==========================================

builder.Services.Configure<ForwardedHeadersOptions>(
    options =>
    {
        options.ForwardedHeaders =
            ForwardedHeaders.XForwardedFor |
            ForwardedHeaders.XForwardedProto;

        options.ForwardLimit = 1;

        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();

        // Trust only the local Nginx reverse proxy.
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);
    }
);

// ==========================================
// Database configuration
// ==========================================

var connectionString =
    builder.Configuration.GetConnectionString(
        "DefaultConnection"
    )
    ?? throw new InvalidOperationException(
        "Database connection string is missing."
    );

var sqliteConnectionString =
    new SqliteConnectionStringBuilder(connectionString)
    {
        ForeignKeys = true
    };

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(
        sqliteConnectionString.ToString()
    )
);

// ==========================================
// CORS configuration
// ==========================================

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddCors(options =>
    {
        options.AddPolicy("ReactPolicy", policy =>
        {
            policy.WithOrigins(
                    "http://localhost:5173",
                    "http://localhost:3000"
                )
                .AllowAnyHeader()
                .AllowAnyMethod()
                .WithExposedHeaders("Retry-After");
        });
    });
}

// ==========================================
// Application services
// ==========================================

builder.Services.AddControllers();

builder.Services.AddProblemDetails();

builder.Services.AddMemoryCache();

builder.Services.AddScoped<FinancialReportingService>();

builder.Services.AddSingleton<SessionSecurityService>();

// AI assistant (provider chosen by "Ai:Provider": Mock or Ollama).
builder.Services.AddAiAssistant(builder.Configuration);

builder.Services.AddScoped<
    IPasswordHasher<User>,
    PasswordHasher<User>
>();

// ==========================================
// JWT configuration
// ==========================================

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException(
        "JWT key is missing."
    );

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException(
        "JWT issuer is missing."
    );

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException(
        "JWT audience is missing."
    );

builder.Services
    .AddAuthentication(
        JwtBearerDefaults.AuthenticationScheme
    )
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters =
            new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateLifetime = true,
                ValidateIssuerSigningKey = true,

                ValidIssuer = jwtIssuer,
                ValidAudience = jwtAudience,

                IssuerSigningKey =
                    new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes(jwtKey)
                    ),

                ValidAlgorithms = new[]
                {
                    SecurityAlgorithms.HmacSha256
                },

                ClockSkew = TimeSpan.Zero
            };

        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var principal = context.Principal;

                string? userIdClaim = principal?
                    .FindFirst(
                        JwtRegisteredClaimNames.Sub
                    )?.Value;

                string? tokenId = principal?
                    .FindFirst(
                        JwtRegisteredClaimNames.Jti
                    )?.Value;

                string? passwordState = principal?
                    .FindFirst(
                        SessionSecurityService
                            .PasswordStateClaim
                    )?.Value;

                if (!long.TryParse(
                        userIdClaim,
                        out long userId
                    ) ||
                    userId <= 0 ||
                    string.IsNullOrWhiteSpace(tokenId) ||
                    string.IsNullOrWhiteSpace(passwordState))
                {
                    context.Fail(
                        "Invalid authentication session."
                    );

                    return;
                }

                var services =
                    context.HttpContext.RequestServices;

                var sessionSecurity =
                    services.GetRequiredService<
                        SessionSecurityService
                    >();

                if (sessionSecurity.IsRevoked(tokenId))
                {
                    context.Fail(
                        "Authentication session revoked."
                    );

                    return;
                }

                var db = services.GetRequiredService<
                    AppDbContext
                >();

                var passwordHash = await db.Passwords
                    .AsNoTracking()
                    .Where(p =>
                        p.UserId == userId &&
                        db.Users.Any(
                            u => u.UserId == userId
                        )
                    )
                    .Select(p => p.PasswordHash)
                    .SingleOrDefaultAsync(
                        context.HttpContext.RequestAborted
                    );

                if (passwordHash == null ||
                    !sessionSecurity.ValidatePasswordState(
                        userId,
                        passwordHash,
                        passwordState
                    ))
                {
                    context.Fail(
                        "Authentication session expired or revoked."
                    );
                }
            }
        };
    });

builder.Services.AddAuthorization();

// ==========================================
// Authentication rate limiting
// ==========================================

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

    options.OnRejected = async (
        context,
        cancellationToken
    ) =>
    {
        var response = context.HttpContext.Response;

        if (context.Lease.TryGetMetadata(
                MetadataName.RetryAfter,
                out TimeSpan retryAfter))
        {
            response.Headers["Retry-After"] =
                Math.Ceiling(
                    retryAfter.TotalSeconds
                ).ToString(
                    System.Globalization.CultureInfo
                        .InvariantCulture
                );
        }

        await response.WriteAsJsonAsync(
            new
            {
                message =
                    "Too many requests. Please try again later."
            },
            cancellationToken
        );
    };

    options.AddPolicy("login", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetIpAddress(context),
            factory: _ => CreateLimiter(
                5,
                TimeSpan.FromMinutes(1)
            )
        )
    );

    options.AddPolicy("registration", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetIpAddress(context),
            factory: _ => CreateLimiter(
                5,
                TimeSpan.FromMinutes(5)
            )
        )
    );

    options.AddPolicy("profile-update", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetUserPartition(context),
            factory: _ => CreateLimiter(
                5,
                TimeSpan.FromMinutes(5)
            )
        )
    );

    options.AddPolicy("password-change", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetUserPartition(context),
            factory: _ => CreateLimiter(
                5,
                TimeSpan.FromMinutes(5)
            )
        )
    );

    // AI chat: per user, configurable with "Ai:RequestsPerMinute".
    int aiRequestsPerMinute = Math.Max(1,
        builder.Configuration.GetValue<int?>("Ai:RequestsPerMinute") ?? 20);

    options.AddPolicy("ai-chat", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetUserPartition(context),
            factory: _ => CreateLimiter(
                aiRequestsPerMinute,
                TimeSpan.FromMinutes(1)
            )
        )
    );

    options.AddPolicy("account-deletion", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey:
                GetUserPartition(context),
            factory: _ => CreateLimiter(
                3,
                TimeSpan.FromMinutes(5)
            )
        )
    );
});

// ==========================================
// Application middleware
// ==========================================

var app = builder.Build();

// Process trusted reverse proxy headers before
// authentication and IP-based rate limiting.
app.UseForwardedHeaders();

// Create the AI assistant's tables if they don't exist yet. A failure here
// only affects the assistant, so the rest of the site still starts.
using (var scope = app.Services.CreateScope())
{
    try
    {
        await AiSchemaInitializer.EnsureCreatedAsync(
            scope.ServiceProvider.GetRequiredService<AppDbContext>()
        );
    }
    catch (Exception ex)
    {
        app.Logger.LogError(
            ex,
            "Could not create AI assistant tables; the assistant will not work."
        );
    }
}

// Return standardized server error responses.
app.UseExceptionHandler();

// Apply routing before endpoint-specific rate limiting.
app.UseRouting();

// Cross-origin requests are only needed in development.
if (app.Environment.IsDevelopment())
{
    app.UseCors("ReactPolicy");
}

// Authentication must precede user-based rate limiting.
app.UseAuthentication();

app.UseRateLimiter();

app.UseAuthorization();

// ==========================================
// API endpoints
// ==========================================

app.MapControllers();

app.MapGet("/api/health", () =>
{
    return Results.Ok(new
    {
        status = "success",
        message = "ASP.NET Core backend is running"
    });
});

app.Run();

// ==========================================
// Rate-limiting helpers
// ==========================================

static string GetIpAddress(HttpContext context)
{
    return context.Connection.RemoteIpAddress?
        .ToString()
        ?? "unknown";
}

static string GetUserPartition(HttpContext context)
{
    string? userId = context.User.FindFirst(
        JwtRegisteredClaimNames.Sub
    )?.Value;

    return context.User.Identity?.IsAuthenticated == true &&
           !string.IsNullOrWhiteSpace(userId)
        ? $"user:{userId}"
        : $"ip:{GetIpAddress(context)}";
}

static FixedWindowRateLimiterOptions CreateLimiter(
    int permitLimit,
    TimeSpan window)
{
    return new FixedWindowRateLimiterOptions
    {
        PermitLimit = permitLimit,
        Window = window,
        QueueLimit = 0,
        AutoReplenishment = true
    };
}

// Lets the test project start the app with WebApplicationFactory<Program>.
public partial class Program { }
