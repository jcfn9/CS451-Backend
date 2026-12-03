using Backend.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Identity;
using System.Text;
using Backend.Models;
using Backend.Services;

var builder = WebApplication.CreateBuilder(args);

// Register SQLite database with foreign-key enforcement.
var connectionString =
    builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Database connection string is missing."
    );

var sqliteConnectionString =
    new SqliteConnectionStringBuilder(connectionString)
    {
        ForeignKeys = true
    };

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(sqliteConnectionString.ToString())
);

// Allow React frontend to access the API
builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactPolicy", policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://localhost:3000"
            )
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// Register API controllers
builder.Services.AddControllers();

builder.Services.AddScoped<FinancialReportingService>();

// Register password hashing service
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();

// Retrieve JWT configuration
var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("JWT key is missing.");

var jwtIssuer = builder.Configuration["Jwt:Issuer"]
    ?? throw new InvalidOperationException("JWT issuer is missing.");

var jwtAudience = builder.Configuration["Jwt:Audience"]
    ?? throw new InvalidOperationException("JWT audience is missing.");

// Configure JWT authentication
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,

            ValidIssuer = jwtIssuer,
            ValidAudience = jwtAudience,

            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtKey)
            ),

            ClockSkew = TimeSpan.Zero
        };
    });

builder.Services.AddAuthorization();
var app = builder.Build();

// Enable CORS
app.UseCors("ReactPolicy");

// Enable authentication and authorization
app.UseAuthentication();
app.UseAuthorization();

// Enable API controllers
app.MapControllers();

// Basic API test endpoint
app.MapGet("/api/health", () =>
{
    return Results.Ok(new
    {
        status = "success",
        message = "ASP.NET Core backend is running"
    });
});

app.Run();