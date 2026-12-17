using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TradingLegacy.Exchange;

public sealed record BybitVerifyResult(bool Ok, string Message, string Permissions);

public sealed class BybitAccountVerifier(HttpClient http)
{
    public async Task<BybitVerifyResult> VerifyAsync(string apiKey, string apiSecret, bool testnet, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(apiSecret))
            return new(false, "API Key и API Secret обязательны.", "None");

        try
        {
            var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            const string recvWindow = "5000";
            var preSign = ts + apiKey + recvWindow;
            var sign = Convert.ToHexString(HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(apiSecret),
                Encoding.UTF8.GetBytes(preSign))).ToLowerInvariant();

            using var req = new HttpRequestMessage(HttpMethod.Get, (testnet ? "https://api-testnet.bybit.com" : "https://api.bybit.com") + "/v5/user/query-api");
            req.Headers.Add("X-BAPI-API-KEY", apiKey);
            req.Headers.Add("X-BAPI-SIGN", sign);
            req.Headers.Add("X-BAPI-SIGN-TYPE", "2");
            req.Headers.Add("X-BAPI-TIMESTAMP", ts);
            req.Headers.Add("X-BAPI-RECV-WINDOW", recvWindow);

            using var resp = await http.SendAsync(req, ct);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(ct));
            var retCode = doc.RootElement.GetProperty("retCode").GetInt32();
            if (retCode != 0)
            {
                var retMsg = doc.RootElement.TryGetProperty("retMsg", out var m) ? m.GetString() : "Bybit API error";
                return new(false, $"Ошибка Bybit: {retMsg}", "Invalid");
            }

            var readOnly = doc.RootElement.GetProperty("result").GetProperty("readOnly").GetInt32();
            if (doc.RootElement.GetProperty("result").TryGetProperty("permissions", out var pm) && pm.TryGetProperty("Wallet", out var wallet)
                && wallet.EnumerateArray().Any(x => x.GetString() == "Withdraw"))
                return new(false, "Ключ с правом вывода средств не принимается. Отключите Withdraw.", "Invalid");
            var perms = readOnly == 1 ? "ReadOnly" : "ContractTrade";
            return new(true, "Ключ подтвержден биржей Bybit.", perms);
        }
        catch (Exception ex)
        {
            return new(false, $"Сбой соединения с Bybit: {ex.Message}", "Error");
        }
    }
}
