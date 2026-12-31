using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace ExpenseFlow.Application.Auth;

/// <summary>Creates opaque refresh tokens and the hashes they are stored under.</summary>
internal static class RefreshTokenValue
{
    /// <summary>256 random bits, base64url encoded.</summary>
    public static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// Lower-case SHA-256 hex. A fast hash is enough because the input is random, not a password.
    /// </summary>
    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
