namespace TradingLegacy.Strategies;

public sealed record StrategyAddonFlags(
    bool EmaAlignment1H = false,
    bool RsiFilter = false,
    bool AtrVolatility = false,
    bool CandleQuality = false,
    string Speed = "medium");

public sealed record SignalCandidate(
    string Symbol,
    string Side,
    decimal EntryPrice,
    decimal StopLoss,
    decimal TakeProfit,
    int Confidence,
    string Rank,
    string Reason,
    DateTime CandleCloseUtc);

public sealed class MultiTfSmcStrategy
{
    public SignalCandidate? Evaluate(
        string symbol,
        ReadOnlySpan<Candle> d1Closed,
        ReadOnlySpan<Candle> h1Closed,
        ReadOnlySpan<Candle> m15Closed,
        ReadOnlySpan<Candle> btcH1Closed,
        StrategyAddonFlags addons)
    {
        if (d1Closed.Length < 22 || h1Closed.Length < 40 || m15Closed.Length < 25)
            return null;

        var d1Ema = Indicators.Ema(d1Closed, 20);
        ref readonly var prevDay = ref d1Closed[^1];
        ref readonly var cur15 = ref m15Closed[^1];
        var price = cur15.Close;
        if (price <= 0m || d1Ema <= 0m) return null;

        var d1Bull = price > d1Ema || (cur15.Low <= prevDay.Low && price > prevDay.Low);
        var d1Bear = price < d1Ema || (cur15.High >= prevDay.High && price < prevDay.High);
        if (d1Bull == d1Bear) return null;

        // BTC Alignment Filter
        if (!symbol.Equals("BTCUSDT", StringComparison.OrdinalIgnoreCase) && btcH1Closed.Length >= 8)
        {
            var btcLow6 = btcH1Closed[^2].Low;
            var btcHigh6 = btcH1Closed[^2].High;
            for (var i = btcH1Closed.Length - 6; i < btcH1Closed.Length - 1; i++)
            {
                if (btcH1Closed[i].Low < btcLow6) btcLow6 = btcH1Closed[i].Low;
                if (btcH1Closed[i].High > btcHigh6) btcHigh6 = btcH1Closed[i].High;
            }
            if (d1Bull && btcH1Closed[^1].Close <= btcLow6) return null;
            if (d1Bear && btcH1Closed[^1].Close >= btcHigh6) return null;
        }

        // Add-on 1: EMA Alignment 1H
        if (addons.EmaAlignment1H)
        {
            var h1Ema = Indicators.Ema(h1Closed, 50);
            if (d1Bull && price < h1Ema) return null;
            if (d1Bear && price > h1Ema) return null;
        }

        // Add-on 2: RSI Filter
        if (addons.RsiFilter)
        {
            var rsi = Indicators.Rsi(m15Closed, 14);
            if (d1Bull && rsi > 65m) return null;
            if (d1Bear && rsi < 35m) return null;
        }

        var m15Atr = Indicators.Atr(m15Closed, 14);
        if (m15Atr <= 0m) return null;

        // Add-on 3: ATR Volatility Filter
        if (addons.AtrVolatility && (m15Atr / price) < 0.003m)
            return null;

        // Add-on 4: Candle Quality Filter
        if (addons.CandleQuality)
        {
            var range = cur15.High - cur15.Low;
            var body = Math.Abs(cur15.Close - cur15.Open);
            if (range <= 0m || body / range < 0.45m) return null;
        }

        // Trade speed: how strict the entry has to be. "auto" follows current volatility.
        var speed = addons.Speed != "auto" ? addons.Speed
            : m15Atr / price >= 0.006m ? "low"
            : m15Atr / price <= 0.0025m ? "high" : "medium";
        var volumeFactor = speed == "low" ? 1.5m : speed == "high" ? 1.05m : 1.25m;
        var maxStop = speed == "low" ? 0.025m : 0.035m;

        var avgVol = Indicators.SmaVolume(m15Closed[..^1], 20);
        if (avgVol <= 0m || cur15.Volume < avgVol * volumeFactor) return null;

        // 15m Sweep + MSS
        var lastIdx = m15Closed.Length - 1;
        ref readonly var prev15 = ref m15Closed[lastIdx - 1];

        var min12 = m15Closed[lastIdx - 2].Low;
        var max12 = m15Closed[lastIdx - 2].High;
        for (var i = Math.Max(0, lastIdx - 13); i < lastIdx - 2; i++)
        {
            if (m15Closed[i].Low < min12) min12 = m15Closed[i].Low;
            if (m15Closed[i].High > max12) max12 = m15Closed[i].High;
        }

        var reasons = new List<string> { d1Bull ? "1D Bullish" : "1D Bearish" };

        if (d1Bull)
        {
            var swept = prev15.Low < min12 && prev15.Close > min12;
            var mss = cur15.Close > prev15.High && cur15.Close > cur15.Open;
            if (!swept || !mss) return null;

            var sl = Math.Min(prev15.Low, cur15.Low) - m15Atr * 0.5m;
            var risk = price - sl;
            if (risk <= 0m || risk / price > maxStop) return null;

            var tp = price + risk * 3.0m;
            reasons.Add("15m Sweep Low + MSS");
            return new SignalCandidate(symbol, "Buy", price, sl, tp, 86, "SS", string.Join(" • ", reasons), cur15.Timestamp.AddMinutes(15));
        }
        else
        {
            var swept = prev15.High > max12 && prev15.Close < max12;
            var mss = cur15.Close < prev15.Low && cur15.Close < cur15.Open;
            if (!swept || !mss) return null;

            var sl = Math.Max(prev15.High, cur15.High) + m15Atr * 0.5m;
            var risk = sl - price;
            if (risk <= 0m || risk / price > maxStop) return null;

            var tp = price - risk * 3.0m;
            reasons.Add("15m Sweep High + MSS");
            return new SignalCandidate(symbol, "Sell", price, sl, tp, 86, "SS", string.Join(" • ", reasons), cur15.Timestamp.AddMinutes(15));
        }
    }
}
