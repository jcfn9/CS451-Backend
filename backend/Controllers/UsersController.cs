
using Backend.Data;
using Backend.DTOs;
using Backend.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.RateLimiting;

namespace Backend.Controllers;

[ApiController]
[Authorize]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private readonly AppDbContext _db;

    private readonly IPasswordHasher<User> _passwordHasher;

    public UsersController(
        AppDbContext db,
        IPasswordHasher<User> passwordHasher)
    {
        _db = db;
        _passwordHasher = passwordHasher;
    }

    // ==========================================
    // Authentication and profile helpers
    // ==========================================

    private bool TryGetUserId(out long userId)
    {
        string? claim = User.FindFirst(
            JwtRegisteredClaimNames.Sub
        )?.Value;

        return long.TryParse(claim, out userId)
            && userId > 0;
    }

    private static UserProfileResponse MapProfile(User user)
    {
        return new UserProfileResponse
        {
            UserId = user.UserId,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Username = user.Username,
            Email = user.Email,
            DateCreated = user.DateCreated
        };
    }

    private async Task<Password?> GetPassword(
        long userId,
        CancellationToken cancellationToken)
    {
        return await _db.Passwords.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
    }

    private bool VerifyPassword(
        User user,
        Password? password,
        string suppliedPassword)
    {
        if (password == null)
        {
            return false;
        }

        try
        {
            var result = _passwordHasher.VerifyHashedPassword(
                user,
                password.PasswordHash,
                suppliedPassword
            );

            return result != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // ==========================================
    // Step 110: Retrieve authenticated profile
    // GET /api/users/me
    // ==========================================

    [HttpGet("me")]
    public async Task<IActionResult> GetProfile(
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        var user = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(
                u => u.UserId == userId,
                cancellationToken
            );

        if (user == null)
        {
            return Unauthorized();
        }

        return Ok(MapProfile(user));
    }

    // ==========================================
    // Step 110: Update authenticated profile
    // PUT /api/users/me
    // ==========================================

    [EnableRateLimiting("profile-update")]
    [HttpPut("me")]
    public async Task<IActionResult> UpdateProfile(
        [FromBody] UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        string firstName = request.FirstName.Trim();
        string lastName = request.LastName.Trim();
        string username = request.Username.Trim();
        string email = request.Email.Trim().ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(firstName) ||
            string.IsNullOrWhiteSpace(lastName) ||
            string.IsNullOrWhiteSpace(username))
        {
            return BadRequest(new
            {
                message = "Name and username are required."
            });
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                cancellationToken
            );

        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.UserId == userId,
            cancellationToken
        );

        if (user == null)
        {
            return Unauthorized();
        }

        var password = await GetPassword(
            userId,
            cancellationToken
        );

        if (!VerifyPassword(
            user,
            password,
            request.CurrentPassword))
        {
            return BadRequest(new
            {
                message = "Current password is incorrect."
            });
        }

        bool emailExists = await _db.Users.AnyAsync(
            u => u.UserId != userId &&
                 u.Email.ToLower() == email,
            cancellationToken
        );

        if (emailExists)
        {
            return Conflict(new
            {
                message = "An account with this email already exists."
            });
        }

        string normalizedUsername = username.ToLowerInvariant();

        bool usernameExists = await _db.Users.AnyAsync(
            u => u.UserId != userId &&
                 u.Username.ToLower() == normalizedUsername,
            cancellationToken
        );

        if (usernameExists)
        {
            return Conflict(new
            {
                message = "This username is already taken."
            });
        }

        user.FirstName = firstName;
        user.LastName = lastName;
        user.Username = username;
        user.Email = email;

        try
        {
            await _db.SaveChangesAsync(cancellationToken);

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException is SqliteException sqlite &&
                  sqlite.SqliteExtendedErrorCode == 2067)
        {
            return Conflict(new
            {
                message = "The email or username is already in use."
            });
        }

        return Ok(MapProfile(user));
    }

    // ==========================================
    // Step 111: Change password
    // PUT /api/users/me/password
    // ==========================================

    [EnableRateLimiting("password-change")]
    [HttpPut("me/password")]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                cancellationToken
            );

        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.UserId == userId,
            cancellationToken
        );

        if (user == null)
        {
            return Unauthorized();
        }

        var password = await GetPassword(
            userId,
            cancellationToken
        );

        if (password == null ||
            !VerifyPassword(
                user,
                password,
                request.CurrentPassword))
        {
            return BadRequest(new
            {
                message = "Current password is incorrect."
            });
        }

        if (VerifyPassword(
            user,
            password,
            request.NewPassword))
        {
            return BadRequest(new
            {
                message =
                    "The new password must differ from the current password."
            });
        }

        password.PasswordHash =
            _passwordHasher.HashPassword(
                user,
                request.NewPassword
            );

        password.DateCreated =
            DateTime.UtcNow.ToString("O");

        await _db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return NoContent();
    }

    // ==========================================
    // Step 112: Permanently delete account
    // DELETE /api/users/me
    // ==========================================

    [EnableRateLimiting("account-deletion")]
    [HttpDelete("me")]
    public async Task<IActionResult> DeleteAccount(
        [FromBody] DeleteAccountRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out long userId))
        {
            return Unauthorized();
        }

        if (!string.Equals(
            request.Confirmation,
            "DELETE",
            StringComparison.Ordinal))
        {
            return BadRequest(new
            {
                message = "Enter DELETE to confirm account deletion."
            });
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(
                cancellationToken
            );

        var user = await _db.Users.FirstOrDefaultAsync(
            u => u.UserId == userId,
            cancellationToken
        );

        if (user == null)
        {
            return Unauthorized();
        }

        var password = await GetPassword(
            userId,
            cancellationToken
        );

        if (!VerifyPassword(
            user,
            password,
            request.CurrentPassword))
        {
            return BadRequest(new
            {
                message = "Current password is incorrect."
            });
        }

        // Delete wishlist items before their parent wishlists.
        await _db.WishlistItems
            .Where(item => _db.Wishlists.Any(
                wishlist =>
                    wishlist.WishlistId == item.WishlistId &&
                    wishlist.UserId == userId
            ))
            .ExecuteDeleteAsync(cancellationToken);

        await _db.Wishlists
            .Where(w => w.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete recurring income.
        await _db.UserIncome
            .Where(i => i.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete recurring expenses.
        await _db.UserExpenses
            .Where(e => e.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete emergency savings.
        await _db.EmergencyFunds
            .Where(f => f.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete monthly financial targets.
        await _db.MonthlyGoals
            .Where(g => g.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete transaction history.
        await _db.Transactions
            .Where(t => t.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete stored AI chat records.
        await _db.AIChats
            .Where(c => c.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete AI assistant conversations and their messages.
        await _db.AiMessages
            .Where(m => _db.AiConversations.Any(c =>
                c.ConversationId == m.ConversationId &&
                c.UserId == userId))
            .ExecuteDeleteAsync(cancellationToken);

        await _db.AiConversations
            .Where(c => c.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete authentication credentials.
        await _db.Passwords
            .Where(p => p.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);

        // Delete the user after all dependent records.
        _db.Users.Remove(user);

        await _db.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);

        return NoContent();
    }
}
