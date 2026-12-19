using System.Collections.Concurrent;
using System.Text.Json;

namespace TradingLegacy.Exchange;

public sealed class BybitPublicMarketClient(HttpClient http)
{
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<Candle>>>> _cache = new();
    public async Task<IReadOnlyList<Candle>> GetKlinesAsync(string symbol, string interval, int limit = 1000,
        long? end = null, CancellationToken ct = default)
    {
        var key = $"{symbol}:{interval}:{limit}:{end}";
        var lazy = _cache.GetOrAdd(key, _ => new Lazy<Task<IReadOnlyList<Candle>>>(() => FetchAsync(symbol, interval, limit, end, CancellationToken.None)));
        try { return await lazy.Value.WaitAsync(ct); }
        finally { _cache.TryRemove(key, out _); } // only merge concurrent requests, never keep old candles
    }
    public async Task<IReadOnlyList<Candle>> GetHistoryAsync(string symbol, string interval, int total,
        CancellationToken ct = default)
    {
        var all = new List<Candle>();
        long? end = null;
        while (all.Count < total)
        {
            var requested = Math.Min(1000, total-all.Count);
            var batch = await GetKlinesAsync(symbol, interval, requested, end, ct);
            if (batch.Count == 0) break;
            all.InsertRange(0, batch);
            var oldest = batch[0].Timestamp;
            end = new DateTimeOffset(DateTime.SpecifyKind(oldest, DateTimeKind.Utc)).ToUnixTimeMilliseconds()-1;
            if (batch.Count < requested-1) break; // newest candle may still be open
        }
        return all.OrderBy(x=>x.Timestamp).TakeLast(total).ToArray();
    }
    public async Task<IReadOnlyList<MarketTicker>> GetLinearTickersAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("/v5/market/tickers?category=linear", ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
        if (doc.RootElement.GetProperty("retCode").GetInt32() != 0)
            throw new HttpRequestException("Bybit ticker API returned an error.");
        var list = doc.RootElement.GetProperty("result").GetProperty("list");
        return list.EnumerateArray().Select(x => new MarketTicker(
            x.GetProperty("symbol").GetString() ?? "",
            ParseDecimal(x, "lastPrice"), ParseDecimal(x, "price24hPcnt") * 100m,
            ParseDecimal(x, "volume24h"), ParseDecimal(x, "turnover24h"),
            ParseDecimal(x, "highPrice24h"), ParseDecimal(x, "lowPrice24h")))
            .Where(x => x.Symbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase) && x.LastPrice > 0m)
            .ToArray();
    }

    private static decimal ParseDecimal(JsonElement row, string name) =>
        row.TryGetProperty(name, out var value) && decimal.TryParse(value.GetString(), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    private async Task<IReadOnlyList<Candle>> FetchAsync(string symbol,string interval,int limit,long? end,CancellationToken ct)
    {
        for (var attempt=0; attempt<4; attempt++)
        {
            var url=$"/v5/market/kline?category=linear&symbol={Uri.EscapeDataString(symbol)}&interval={interval}&limit={limit}"+(end is null?"":$"&end={end}");
            using var response=await http.GetAsync(url,ct);
            if ((int)response.StatusCode==429) { await Task.Delay(TimeSpan.FromMilliseconds(500*(attempt+1)),ct); continue; }
            response.EnsureSuccessStatusCode();
            using var doc=JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
            if(doc.RootElement.GetProperty("retCode").GetInt32()!=0) throw new HttpRequestException("Bybit kline API returned an error.");
            var rows=doc.RootElement.GetProperty("result").GetProperty("list").EnumerateArray()
                .Select(x=>new Candle(DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(x[0].GetString()!,CultureInfo.InvariantCulture)).UtcDateTime,
                    decimal.Parse(x[1].GetString()!,CultureInfo.InvariantCulture),decimal.Parse(x[2].GetString()!,CultureInfo.InvariantCulture),
                    decimal.Parse(x[3].GetString()!,CultureInfo.InvariantCulture),decimal.Parse(x[4].GetString()!,CultureInfo.InvariantCulture),
                    decimal.Parse(x[5].GetString()!,CultureInfo.InvariantCulture))).OrderBy(x=>x.Timestamp).ToArray();
            var now=DateTime.UtcNow;
            return rows.Where(c => c.Timestamp + (interval=="D" ? TimeSpan.FromDays(1) : TimeSpan.FromMinutes(int.Parse(interval,CultureInfo.InvariantCulture))) <= now).ToArray();
        }
        throw new HttpRequestException("Bybit rate limit exceeded after retries.");
    }
}

public sealed record MarketTicker(string Symbol, decimal LastPrice, decimal Change24hPercent, decimal Volume24h, decimal Turnover24h, decimal High24h, decimal Low24h);
