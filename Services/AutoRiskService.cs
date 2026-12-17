namespace TradingLegacy.Services;

public sealed record AutoRiskResult(
    decimal RiskPercent,
    decimal RiskAmountUsdt,
    decimal PositionSizeUnits,
    decimal NotionalValueUsdt);

public static class AutoRiskService
{
    public static readonly decimal[] Percents = [0.5m, 1m, 2m, 3m, 5m];
    private const decimal MaxLeverage = 5m;

    /// <summary>The chosen percent is the ceiling; the real risk is reduced by trade speed and stop distance.</summary>
    public static AutoRiskResult Calculate(decimal balanceUsdt, decimal maxRiskPercent, string speed, decimal entryPrice, decimal stopLoss)
    {
        var stop = Math.Abs(entryPrice - stopLoss);
        if (balanceUsdt <= 0m || maxRiskPercent <= 0m || entryPrice <= 0m || stop <= 0m)
            return new(0m, 0m, 0m, 0m);

        var stopRatio = stop / entryPrice;
        var stopFactor = stopRatio <= 0.01m ? 1m : stopRatio <= 0.02m ? 0.75m : 0.5m;
        var factor = speed switch
        {
            "low" => 0.5m * stopFactor,
            "medium" => 0.75m * stopFactor,
            "high" => 1m,
            _ => stopFactor
        };

        var qty = balanceUsdt * maxRiskPercent / 100m * factor / stop;
        qty = Math.Min(qty, balanceUsdt * MaxLeverage / entryPrice);
        qty = Math.Round(qty, 6, MidpointRounding.ToZero);
        var risk = qty * stop;
        return new(Math.Round(risk / balanceUsdt * 100m, 2), Math.Round(risk, 2), qty, Math.Round(qty * entryPrice, 2));
    }
}
