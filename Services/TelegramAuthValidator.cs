using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace TradingLegacy.Services;

public sealed record TelegramIdentity(long Id, string? Username, string? FirstName);

public static class TelegramAuthValidator
{
    public static bool TryValidate(string initData, string botToken, out TelegramIdentity? user)
    {
        user = null;
        if (string.IsNullOrWhiteSpace(initData) || string.IsNullOrWhiteSpace(botToken))
            return false;

        var parsed = QueryHelpers.ParseQuery(initData);
        if (!parsed.TryGetValue("hash", out var hashValues))
            return false;

        var expectedHash = hashValues.ToString();
        var dataCheckString = string.Join("\n", parsed
            .Where(kv => !kv.Key.Equals("hash", StringComparison.Ordinal))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}"));

        var secretKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes("WebAppData"), Encoding.UTF8.GetBytes(botToken));
        var actualHash = Convert.ToHexString(HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString))).ToLowerInvariant();

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(actualHash),
                Encoding.UTF8.GetBytes(expectedHash.ToLowerInvariant())))
            return false;

        if (parsed.TryGetValue("user", out var userJson))
        {
            using var doc = JsonDocument.Parse(userJson.ToString());
            var root = doc.RootElement;
            var id = root.GetProperty("id").GetInt64();
            var username = root.TryGetProperty("username", out var u) ? u.GetString() : null;
            var firstName = root.TryGetProperty("first_name", out var f) ? f.GetString() : null;
            user = new TelegramIdentity(id, username, firstName);
        }

        return user is not null;
    }
}
