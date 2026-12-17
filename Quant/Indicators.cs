namespace TradingLegacy.Quant;

public static class Indicators
{
    private static decimal TrueRange(in Candle cur, decimal prevClose) =>
        Math.Max(cur.High - cur.Low, Math.Max(Math.Abs(cur.High - prevClose), Math.Abs(cur.Low - prevClose)));

    public static decimal Atr(ReadOnlySpan<Candle> c, int period = 14)
    {
        if (c.Length <= period) return 0m;
        decimal sum = 0m;
        for (var i = 1; i <= period; i++) sum += TrueRange(in c[i], c[i - 1].Close);
        var atr = sum / period;
        for (var i = period + 1; i < c.Length; i++)
            atr = (atr * (period - 1) + TrueRange(in c[i], c[i - 1].Close)) / period;
        return atr;
    }

    public static decimal Ema(ReadOnlySpan<Candle> c, int period)
    {
        if (c.Length < period || period <= 0) return 0m;
        decimal sum = 0m;
        for (var i = 0; i < period; i++) sum += c[i].Close;
        var ema = sum / period;
        var k = 2m / (period + 1m);
        for (var i = period; i < c.Length; i++)
            ema = (c[i].Close - ema) * k + ema;
        return ema;
    }

    public static decimal SmaVolume(ReadOnlySpan<Candle> c, int period = 20)
    {
        if (c.Length < period || period <= 0) return 0m;
        decimal sum = 0m;
        for (var i = c.Length - period; i < c.Length; i++) sum += c[i].Volume;
        return sum / period;
    }

    public static decimal Rsi(ReadOnlySpan<Candle> c, int period = 14)
    {
        if (c.Length <= period) return 50m;
        decimal avgGain = 0m, avgLoss = 0m;
        for (var i = 1; i <= period; i++)
        {
            var diff = c[i].Close - c[i - 1].Close;
            if (diff > 0) avgGain += diff; else avgLoss -= diff;
        }
        avgGain /= period;
        avgLoss /= period;
        for (var i = period + 1; i < c.Length; i++)
        {
            var diff = c[i].Close - c[i - 1].Close;
            avgGain = (avgGain * (period - 1) + (diff > 0 ? diff : 0m)) / period;
            avgLoss = (avgLoss * (period - 1) + (diff < 0 ? -diff : 0m)) / period;
        }
        if (avgGain == 0 && avgLoss == 0) return 50m;
        return avgLoss == 0 ? 100m : 100m - 100m / (1m + avgGain / avgLoss);
    }
}
