using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TradingLegacy.Exchange;

public sealed record InstrumentSpec(decimal QtyStep, decimal MinQty, decimal TickSize)
{
    public decimal FloorQty(decimal qty)
    {
        var q = QtyStep > 0 ? Math.Floor(qty / QtyStep) * QtyStep : qty;
        return q < MinQty ? 0m : q;
    }
    public decimal RoundPrice(decimal p) => TickSize > 0 ? Math.Round(p / TickSize) * TickSize : p;
}

/// <summary>Signed Bybit V5 client for linear USDT contracts, one-way position mode.</summary>
public sealed class BybitTradeClient(HttpClient http, string apiKey, string apiSecret, bool testnet)
{
    private readonly string _base = testnet ? "https://api-testnet.bybit.com" : "https://api.bybit.com";

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, string query, object? body, CancellationToken ct)
    {
        var json = body is null ? null : JsonSerializer.Serialize(body);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var payload = ts + apiKey + "5000" + (json ?? query);
        var sign = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(apiSecret), Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
        using var req = new HttpRequestMessage(method, _base + path + (query.Length > 0 ? "?" + query : ""));
        if (json is not null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        req.Headers.Add("X-BAPI-API-KEY", apiKey);
        req.Headers.Add("X-BAPI-TIMESTAMP", ts);
        req.Headers.Add("X-BAPI-RECV-WINDOW", "5000");
        req.Headers.Add("X-BAPI-SIGN", sign);
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        var node = JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)) ?? throw new InvalidOperationException("Пустой ответ Bybit");
        if ((node["retCode"]?.GetValue<int>() ?? -1) != 0) throw new InvalidOperationException("Bybit: " + node["retMsg"]);
        return node["result"] ?? new JsonObject();
    }

    private static decimal Dec(JsonNode? n) =>
        decimal.TryParse(n?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    private static string Num(decimal d) => d.ToString("0.########", CultureInfo.InvariantCulture);

    public async Task<decimal> GetAvailableBalanceAsync(CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, "/v5/account/wallet-balance", "accountType=UNIFIED", null, ct);
        return Dec(r["list"]?[0]?["totalAvailableBalance"]);
    }

    public async Task<InstrumentSpec> GetSpecAsync(string symbol, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, "/v5/market/instruments-info", $"category=linear&symbol={symbol}", null, ct);
        var i = r["list"]?[0] ?? throw new InvalidOperationException("Инструмент не найден: " + symbol);
        return new(Dec(i["lotSizeFilter"]?["qtyStep"]), Dec(i["lotSizeFilter"]?["minOrderQty"]), Dec(i["priceFilter"]?["tickSize"]));
    }

    public async Task<decimal> GetLastPriceAsync(string symbol, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, "/v5/market/tickers", $"category=linear&symbol={symbol}", null, ct);
        return Dec(r["list"]?[0]?["lastPrice"]);
    }

    public async Task<(decimal Size, decimal AvgPrice, decimal Leverage)> GetPositionAsync(string symbol, CancellationToken ct)
    {
        var r = await SendAsync(HttpMethod.Get, "/v5/position/list", $"category=linear&symbol={symbol}", null, ct);
        var p = r["list"]?[0];
        var lev = Dec(p?["leverage"]);
        return (Dec(p?["size"]), Dec(p?["avgPrice"]), lev > 0 ? lev : 1m);
    }

    /// <summary>Market order with stop-loss and take-profit attached, so protection lives on the exchange.</summary>
    public Task PlaceMarketAsync(string symbol, string side, decimal qty, decimal stopLoss, decimal takeProfit, string linkId, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, "/v5/order/create", "", new
        {
            category = "linear", symbol, side, orderType = "Market", qty = Num(qty), positionIdx = 0,
            stopLoss = Num(stopLoss), takeProfit = Num(takeProfit), orderLinkId = linkId
        }, ct);

    public async Task<decimal?> GetClosedPnlAsync(string symbol, DateTime openedUtc, CancellationToken ct)
    {
        var start = new DateTimeOffset(DateTime.SpecifyKind(openedUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds();
        var r = await SendAsync(HttpMethod.Get, "/v5/position/closed-pnl", $"category=linear&symbol={symbol}&startTime={start}&limit=20", null, ct);
        var rows = r["list"]?.AsArray();
        return rows is null || rows.Count == 0 ? null : rows.Sum(x => Dec(x?["closedPnl"]));
    }
}
