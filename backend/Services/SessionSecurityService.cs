using Microsoft.Extensions.Caching.Memory;
using System.Security.Cryptography;
using System.Text;

namespace Backend.Services;

public class SessionSecurityService
{
    public const string PasswordStateClaim = "pwd_state";

    private readonly IMemoryCache _cache;
    private readonly byte[] _key;

    public SessionSecurityService(
        IMemoryCache cache,
        IConfiguration configuration)
    {
        _cache = cache;

        string jwtKey = configuration["Jwt:Key"]
            ?? throw new InvalidOperationException(
                "JWT key is missing."
            );

        // Derive a separate key for password-state fingerprints.
        _key = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(jwtKey),
            Encoding.UTF8.GetBytes(
                "StackUnderflow.PasswordState.v1"
            )
        );
    }

    // Generate a keyed fingerprint without exposing
    // the stored password hash.
    public string CreatePasswordState(
        long userId,
        string passwordHash)
    {
        string value = $"{userId}:{passwordHash}";

        byte[] fingerprint = HMACSHA256.HashData(
            _key,
            Encoding.UTF8.GetBytes(value)
        );

        return Convert.ToHexString(fingerprint);
    }

    // Compare the token fingerprint with current database state.
    public bool ValidatePasswordState(
        long userId,
        string passwordHash,
        string suppliedState)
    {
        string expectedState = CreatePasswordState(
            userId,
            passwordHash
        );

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expectedState),
            Encoding.UTF8.GetBytes(suppliedState)
        );
    }

    // Determine whether an individual JWT was revoked.
    public bool IsRevoked(string tokenId)
    {
        return _cache.TryGetValue(
            $"revoked-token:{tokenId}",
            out _
        );
    }

    // Revoke a JWT until its original expiration.
    public void RevokeToken(
        string tokenId,
        DateTimeOffset expiresAt)
    {
        if (expiresAt <= DateTimeOffset.UtcNow)
        {
            return;
        }

        _cache.Set(
            $"revoked-token:{tokenId}",
            true,
            expiresAt
        );
    }
}