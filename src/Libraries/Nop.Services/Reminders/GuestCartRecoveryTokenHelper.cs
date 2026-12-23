using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Nop.Services.Reminders;

/// <summary>
/// Generates and validates HMAC-SHA256 signed tokens for guest shopping cart recovery links
/// </summary>
public static class GuestCartRecoveryTokenHelper
{
    private const string KeyPurposePrefix = "Nop.GuestCartRecovery:";

    /// <summary>
    /// Default token validity period (14 days)
    /// </summary>
    public static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromDays(14);

    /// <summary>
    /// Creates a signed, URL-safe recovery token for a guest customer
    /// </summary>
    /// <param name="customerGuid">Guest customer GUID</param>
    /// <param name="encryptionKey">Store security encryption key</param>
    /// <param name="lifetime">Optional token lifetime (defaults to 14 days)</param>
    /// <param name="utcNow">Optional UTC timestamp override for testing</param>
    /// <returns>URL-safe signed token, or null if encryptionKey is empty</returns>
    public static string CreateToken(Guid customerGuid, string encryptionKey, TimeSpan? lifetime = null, DateTime? utcNow = null)
    {
        if (customerGuid == Guid.Empty || string.IsNullOrWhiteSpace(encryptionKey))
            return null;

        var now = utcNow ?? DateTime.UtcNow;
        var expiresAtUnix = new DateTimeOffset(now.Add(lifetime ?? DefaultTokenLifetime), TimeSpan.Zero).ToUnixTimeSeconds();
        var payload = $"{customerGuid:N}|{expiresAtUnix.ToString(CultureInfo.InvariantCulture)}";
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        var signatureBytes = ComputeSignature(payloadBytes, encryptionKey);

        return $"{Base64UrlEncode(payloadBytes)}.{Base64UrlEncode(signatureBytes)}";
    }

    /// <summary>
    /// Validates a signed guest cart recovery token and extracts the guest customer GUID
    /// </summary>
    /// <param name="token">Signed token from query string</param>
    /// <param name="encryptionKey">Store security encryption key</param>
    /// <param name="customerGuid">Extracted guest customer GUID when valid</param>
    /// <param name="utcNow">Optional UTC timestamp override for testing</param>
    /// <returns>True if the token is syntactically valid, properly signed, and not expired</returns>
    public static bool TryValidateToken(string token, string encryptionKey, out Guid customerGuid, DateTime? utcNow = null)
    {
        customerGuid = Guid.Empty;

        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(encryptionKey))
            return false;

        var parts = token.Split('.');
        if (parts.Length != 2)
            return false;

        if (!TryBase64UrlDecode(parts[0], out var payloadBytes) || !TryBase64UrlDecode(parts[1], out var providedSignatureBytes))
            return false;

        var expectedSignatureBytes = ComputeSignature(payloadBytes, encryptionKey);
        if (providedSignatureBytes.Length != expectedSignatureBytes.Length ||
            !CryptographicOperations.FixedTimeEquals(providedSignatureBytes, expectedSignatureBytes))
            return false;

        var payload = Encoding.UTF8.GetString(payloadBytes);
        var payloadParts = payload.Split('|');
        if (payloadParts.Length != 2)
            return false;

        if (!Guid.TryParseExact(payloadParts[0], "N", out var parsedGuid) || parsedGuid == Guid.Empty)
            return false;

        if (!long.TryParse(payloadParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiresAtUnix))
            return false;

        var nowUnix = new DateTimeOffset(utcNow ?? DateTime.UtcNow, TimeSpan.Zero).ToUnixTimeSeconds();
        if (nowUnix > expiresAtUnix)
            return false;

        customerGuid = parsedGuid;
        return true;
    }

    private static byte[] ComputeSignature(byte[] payloadBytes, string encryptionKey)
    {
        var keyBytes = Encoding.UTF8.GetBytes(KeyPurposePrefix + encryptionKey);
        using var hmac = new HMACSHA256(keyBytes);
        return hmac.ComputeHash(payloadBytes);
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static bool TryBase64UrlDecode(string input, out byte[] bytes)
    {
        bytes = null;
        if (string.IsNullOrEmpty(input))
            return false;

        var base64 = input.Replace('-', '+').Replace('_', '/');
        switch (base64.Length % 4)
        {
            case 2:
                base64 += "==";
                break;
            case 3:
                base64 += "=";
                break;
            case 1:
                return false;
        }

        try
        {
            bytes = Convert.FromBase64String(base64);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
