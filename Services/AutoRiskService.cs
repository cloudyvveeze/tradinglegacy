namespace TradingLegacy.Services;

public sealed record AutoRiskResult(
    bool Valid,
    string? Error,
    decimal RiskAmountUsdt,
    decimal PositionSizeUnits,
    decimal NotionalValueUsdt,
    decimal StopDistancePct);

public static class AutoRiskService
{
    public static AutoRiskResult Calculate(decimal balanceUsdt, decimal riskPercent, decimal entryPrice, decimal stopLoss)
    {
        if (balanceUsdt <= 0m)
            return new(false, "Баланс должен быть больше 0 USDT.", 0m, 0m, 0m, 0m);
        if (riskPercent is <= 0m or > 25m)
            return new(false, "Процент риска должен быть в диапазоне от 0.1% до 25%.", 0m, 0m, 0m, 0m);
        if (entryPrice <= 0m || stopLoss <= 0m)
            return new(false, "Entry и Stop Loss должны быть положительными.", 0m, 0m, 0m, 0m);

        var stopDist = Math.Abs(entryPrice - stopLoss);
        if (stopDist <= 0m)
            return new(false, "Stop Loss не может совпадать с ценой входа.", 0m, 0m, 0m, 0m);

        var riskUsdt = Math.Round(balanceUsdt * (riskPercent / 100m), 2);
        var qty = Math.Round(riskUsdt / stopDist, 4);
        var notional = Math.Round(qty * entryPrice, 2);
        var stopPct = Math.Round((stopDist / entryPrice) * 100m, 2);

        return new(true, null, riskUsdt, qty, notional, stopPct);
    }
}
