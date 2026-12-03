
using Backend.Data;
using Backend.DTOs;
using Backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Backend.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace Backend.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;

private readonly IPasswordHasher<User> _passwordHasher;

private readonly IConfiguration _configuration;

private readonly SessionSecurityService _sessionSecurity;

    public AuthController(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher,
        IConfiguration configuration,
        SessionSecurityService sessionSecurity)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _configuration = configuration;
        _sessionSecurity = sessionSecurity;
    }

    // POST: /api/auth/register
    [AllowAnonymous]
    [EnableRateLimiting("registration")]
    [HttpPost("register")]
    public async Task<IActionResult> Register(
        [FromBody] RegisterRequest request)
    {
        string email = request.Email.Trim().ToLowerInvariant();
        string username = request.Username.Trim();

        if (string.IsNullOrWhiteSpace(username) ||
            string.IsNullOrWhiteSpace(request.FirstName) ||
            string.IsNullOrWhiteSpace(request.LastName))
        {
            return BadRequest(new
            {
                message = "Name and username are required."
            });
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync();

        bool emailExists = await _db.Users.AnyAsync(
            u => u.Email.ToLower() == email
        );

        if (emailExists)
        {
            return Conflict(new
            {
                message = "An account with this email already exists."
            });
        }

        bool usernameExists = await _db.Users.AnyAsync(
            u => u.Username.ToLower() == username.ToLower()
        );

        if (usernameExists)
        {
            return Conflict(new
            {
                message = "This username is already taken."
            });
        }

        var user = new User
        {
            FirstName = request.FirstName.Trim(),
            LastName = request.LastName.Trim(),
            Username = username,
            Email = email,
            DateCreated = DateTime.UtcNow.ToString("O")
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();

        var password = new Password
        {
            UserId = user.UserId,
            PasswordHash = _passwordHasher.HashPassword(
                user,
                request.Password
            ),
            DateCreated = DateTime.UtcNow.ToString("O")
        };

        _db.Passwords.Add(password);
        await _db.SaveChangesAsync();

        await transaction.CommitAsync();

        return StatusCode(
            201,
            CreateAuthResponse(user, password.PasswordHash)
        );
    }

    // POST: /api/auth/login
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [HttpPost("login")]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request)
    {
        string email = request.Email.Trim().ToLowerInvariant();

        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.Email.ToLower() == email
        );

        if (user == null)
        {
            return Unauthorized(new
            {
                message = "Invalid email or password."
            });
        }

        var password = await _db.Passwords.FirstOrDefaultAsync(
            p => p.UserId == user.UserId
        );

        if (password == null)
        {
            return Unauthorized(new
            {
                message = "Invalid email or password."
            });
        }

        PasswordVerificationResult result;

        try
        {
            result = _passwordHasher.VerifyHashedPassword(
                user,
                password.PasswordHash,
                request.Password
            );
        }
        catch (FormatException)
        {
            return Unauthorized(new
            {
                message = "Invalid email or password."
            });
        }

        if (result == PasswordVerificationResult.Failed)
        {
            return Unauthorized(new
            {
                message = "Invalid email or password."
            });
        }

        if (result ==
            PasswordVerificationResult.SuccessRehashNeeded)
        {
            password.PasswordHash =
                _passwordHasher.HashPassword(
                    user,
                    request.Password
                );

            await _db.SaveChangesAsync();
        }

        return Ok(
            CreateAuthResponse(user, password.PasswordHash)
        );
    }

    // GET: /api/auth/me
    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetCurrentUser()
    {
        string? userIdClaim =
            User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;

        if (!long.TryParse(userIdClaim, out long userId))
        {
            return Unauthorized();
        }

        var user = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.UserId == userId);

        if (user == null)
        {
            return Unauthorized();
        }

        return Ok(new
        {
            user.UserId,
            user.FirstName,
            user.LastName,
            user.Username,
            user.Email,
            user.DateCreated
        });
    }

    // Generate JWT authentication token
    private string GenerateToken(
    User user,
    string passwordHash)
{
    var claims = new[]
    {
        new Claim(
            JwtRegisteredClaimNames.Sub,
            user.UserId.ToString()
        ),

        new Claim(
            JwtRegisteredClaimNames.Email,
            user.Email
        ),

        new Claim(
            JwtRegisteredClaimNames.Jti,
            Guid.NewGuid().ToString()
        ),

        new Claim(
            SessionSecurityService.PasswordStateClaim,
            _sessionSecurity.CreatePasswordState(
                user.UserId,
                passwordHash
            )
        )
    };

    var key = new SymmetricSecurityKey(
        Encoding.UTF8.GetBytes(
            _configuration["Jwt:Key"]!
        )
    );

    var credentials = new SigningCredentials(
        key,
        SecurityAlgorithms.HmacSha256
    );

    var token = new JwtSecurityToken(
        issuer: _configuration["Jwt:Issuer"],
        audience: _configuration["Jwt:Audience"],
        claims: claims,
        expires: DateTime.UtcNow.AddHours(1),
        signingCredentials: credentials
    );

    return new JwtSecurityTokenHandler()
        .WriteToken(token);
}

    private AuthResponse CreateAuthResponse(
    User user,
    string passwordHash)
{
    return new AuthResponse
    {
        UserId = user.UserId,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Username = user.Username,
        Email = user.Email,

        Token = GenerateToken(
            user,
            passwordHash
        )
    };
}

// POST: /api/auth/logout
[Authorize]
[HttpPost("logout")]
public IActionResult Logout()
{
    string? tokenId = User.FindFirst(
        JwtRegisteredClaimNames.Jti
    )?.Value;

    string? expiration = User.FindFirst(
        JwtRegisteredClaimNames.Exp
    )?.Value;

    if (string.IsNullOrWhiteSpace(tokenId) ||
        !long.TryParse(expiration, out long expirationUnix))
    {
        return Unauthorized();
    }

    _sessionSecurity.RevokeToken(
        tokenId,
        DateTimeOffset.FromUnixTimeSeconds(
            expirationUnix
        )
    );

    return NoContent();
}
}
