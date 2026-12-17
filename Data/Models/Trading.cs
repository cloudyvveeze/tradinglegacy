namespace TradingLegacy.Data.Models;

public sealed class Trade
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public long SignalRecordId { get; set; }
    public TradingMode Mode { get; set; }
    public long? ExchangeAccountId { get; set; }
    public required string Symbol { get; set; }
    public required string Side { get; set; }
    public decimal Qty { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal TakeProfit { get; set; }
    public string Status { get; set; } = "pending"; // pending | open | closed | failed
    public string? Note { get; set; }
    public decimal? Pnl { get; set; }
    public DateTime OpenedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedUtc { get; set; }
}

public sealed class PaymentRequest
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public PlanTier Tier { get; set; }
    public decimal AmountRub { get; set; }
    public string Status { get; set; } = "pending"; // pending | approved | rejected
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
