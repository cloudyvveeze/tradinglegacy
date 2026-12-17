using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Services;

/// <summary>INTEST = simulation inside the app, TEST = Bybit testnet, LIVE = real Bybit account.</summary>
public sealed class TradeExecutor(AppDbContext db, EncryptionService enc, IHttpClientFactory clients,
    BybitPublicMarketClient market, IConfiguration config, ILogger<TradeExecutor> logger)
{
    private const int MaxOpen = 3, MaxPerDay = 5;

    public BybitTradeClient Client(ExchangeAccount a) => new(clients.CreateClient(),
        enc.Decrypt(a.ApiKeyEncrypted, a.ApiKeySalt), enc.Decrypt(a.ApiSecretEncrypted, a.ApiSecretSalt), a.IsTestnet);

    /// <summary>Returns a short message for the user, or null if nothing should be reported.</summary>
    public async Task<string?> ExecuteAsync(AppUser user, SignalRecord signal, CancellationToken ct)
    {
        var mode = await db.UserTradingSettings.Where(x => x.UserId == user.Id).Select(x => x.Mode).FirstOrDefaultAsync(ct);
        var label = mode.ToString();
        if (DateTime.UtcNow - signal.CreatedUtc > TimeSpan.FromMinutes(3)) return $"{label}: сигнал устарел, вход пропущен";
        if (await db.Trades.AnyAsync(x => x.UserId == user.Id && x.SignalRecordId == signal.Id, ct)) return null;

        var today = DateTime.UtcNow.Date;
        var mine = db.Trades.Where(x => x.UserId == user.Id && x.Mode == mode && x.Status != "failed");
        if (await mine.CountAsync(x => x.Status != "closed", ct) >= MaxOpen) return $"{label}: уже {MaxOpen} открытые сделки";
        if (await mine.CountAsync(x => x.OpenedUtc >= today, ct) >= MaxPerDay) return $"{label}: дневной лимит {MaxPerDay} сделок";
        if (await mine.AnyAsync(x => x.Status != "closed" && x.Symbol == signal.Symbol, ct)) return $"{label}: по {signal.Symbol} сделка уже открыта";

        var risk = await db.UserRiskSettings.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == user.Id, ct)
                   ?? new UserRiskSettings { UserId = user.Id };
        var dayPnl = (await mine.Where(x => x.ClosedUtc >= today).Select(x => x.Pnl).ToListAsync(ct)).Sum(x => x ?? 0m);
        if (dayPnl <= -3m * risk.ReferenceBalanceUsdt * risk.RiskPercent / 100m) return $"{label}: дневной лимит убытка, торговля до завтра остановлена";

        ExchangeAccount? account = null;
        if (mode != TradingMode.INTEST)
        {
            if (mode == TradingMode.LIVE && !await CanUseLiveAsync(user.Id, ct)) return "LIVE: нужен активный тариф Plus или Prime";
            var testnet = mode == TradingMode.TEST;
            var sub = await db.UserSubscriptions.AsNoTracking().Include(x => x.Plan).FirstOrDefaultAsync(x => x.UserId == user.Id, ct);
            var limit = sub is { IsActive: true, Plan: not null } ? sub.Plan.MaxExchangeAccounts : 1;
            var keys = await db.ExchangeAccounts.Where(x => x.UserId == user.Id).OrderBy(x => x.Id).ToListAsync(ct);
            account = (limit < 0 ? keys : keys.Take(limit)).LastOrDefault(
                x => x.IsVerified && x.IsTestnet == testnet && x.PermissionsSummary == "ContractTrade");
            if (account is null) return $"{label}: подключите ключ Bybit с правом торговли";
        }

        var trade = new Trade
        {
            UserId = user.Id, SignalRecordId = signal.Id, Mode = mode, ExchangeAccountId = account?.Id,
            Symbol = signal.Symbol, Side = signal.Side, EntryPrice = signal.EntryPrice,
            StopLoss = signal.StopLoss, TakeProfit = signal.TakeProfit
        };
        var sent = false;
        BybitTradeClient? client = null;
        try
        {
            decimal price, balance = risk.ReferenceBalanceUsdt;
            InstrumentSpec? spec = null;
            if (account is null)
            {
                var last = await market.GetKlinesAsync(signal.Symbol, "1", 3, null, ct);
                price = last.Count > 0 ? last[^1].Close : signal.EntryPrice;
            }
            else
            {
                client = Client(account);
                if ((await client.GetPositionAsync(signal.Symbol, ct)).Size > 0) return $"{label}: на бирже уже есть позиция по {signal.Symbol}";
                price = await client.GetLastPriceAsync(signal.Symbol, ct);
                balance = Math.Min(balance, await client.GetAvailableBalanceAsync(ct));
                spec = await client.GetSpecAsync(signal.Symbol, ct);
            }

            var buy = signal.Side == "Buy";
            var stopDistance = Math.Abs(signal.EntryPrice - signal.StopLoss);
            var outside = buy ? price <= signal.StopLoss || price >= signal.TakeProfit : price >= signal.StopLoss || price <= signal.TakeProfit;
            if (outside || Math.Abs(price - signal.EntryPrice) > stopDistance * 0.3m) return $"{label}: цена ушла от входа, сделка пропущена";

            var qty = AutoRiskService.Calculate(balance, risk.RiskPercent, risk.Speed, price, signal.StopLoss).PositionSizeUnits;
            if (client is not null && spec is not null)
            {
                var leverage = (await client.GetPositionAsync(signal.Symbol, ct)).Leverage;
                qty = spec.FloorQty(Math.Min(qty, balance * leverage * 0.95m / price));
                trade.StopLoss = spec.RoundPrice(signal.StopLoss);
                trade.TakeProfit = spec.RoundPrice(signal.TakeProfit);
            }
            if (qty <= 0) return $"{label}: сумма слишком мала для минимального ордера";
            trade.Qty = qty;
            trade.EntryPrice = price;

            // Saved before sending: the unique index prevents a second order for the same signal.
            db.Trades.Add(trade);
            await db.SaveChangesAsync(ct);

            if (client is not null)
            {
                sent = true;
                await client.PlaceMarketAsync(trade.Symbol, trade.Side, qty, trade.StopLoss, trade.TakeProfit, $"tl-{trade.Id}-{signal.Id}", ct);
                trade.Note = "Ордер отправлен на Bybit";
            }
            trade.Status = "open";
            await db.SaveChangesAsync(CancellationToken.None);
            return $"{label}: открыта сделка {trade.Symbol} {trade.Side}, объём {qty}";
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Execution failed for user {UserId} {Symbol}", user.Id, signal.Symbol);
            if (trade.Id != 0)
            {
                // After a network error the order may still exist: keep it "pending" so the monitor checks the exchange.
                trade.Status = sent ? "pending" : "failed";
                trade.Note = ex.Message;
                await db.SaveChangesAsync(CancellationToken.None);
            }
            return $"{label}: ошибка ордера по {signal.Symbol}: {ex.Message}";
        }
    }

    public async Task<bool> CanUseLiveAsync(string userId, CancellationToken ct)
    {
        if (!config.GetValue("Trading:LiveEnabled", true)) return false;
        var sub = await db.UserSubscriptions.AsNoTracking().Include(x => x.Plan).FirstOrDefaultAsync(x => x.UserId == userId, ct);
        if (sub is { IsActive: true, Plan.AllowLiveMode: true }) return true;
        return await db.UserFeatureEntitlements.AnyAsync(x => x.UserId == userId && x.OverrideLiveAccess, ct);
    }

    /// <summary>Closes finished trades in the journal. SL/TP of real trades are executed by Bybit itself.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        var active = await db.Trades.Where(x => x.Status == "open" || x.Status == "pending").ToListAsync(ct);
        foreach (var t in active)
        {
            try
            {
                if (t.Mode == TradingMode.INTEST)
                {
                    var candles = await market.GetKlinesAsync(t.Symbol, "1", 1000, null, ct);
                    var buy = t.Side == "Buy";
                    foreach (var c in candles.Where(c => c.Timestamp >= t.OpenedUtc))
                    {
                        var stop = buy ? c.Low <= t.StopLoss : c.High >= t.StopLoss;
                        var take = buy ? c.High >= t.TakeProfit : c.Low <= t.TakeProfit;
                        if (!stop && !take) continue;
                        var exit = stop ? t.StopLoss : t.TakeProfit;
                        t.Pnl = Math.Round((buy ? exit - t.EntryPrice : t.EntryPrice - exit) * t.Qty - (exit + t.EntryPrice) * t.Qty * 0.00055m, 2);
                        t.Status = "closed"; t.ClosedUtc = c.Timestamp; t.Note = stop ? "Стоп-лосс" : "Тейк-профит";
                        break;
                    }
                }
                else
                {
                    var account = await db.ExchangeAccounts.FirstOrDefaultAsync(x => x.Id == t.ExchangeAccountId, ct);
                    if (account is null) { t.Status = "closed"; t.ClosedUtc = DateTime.UtcNow; t.Note = "Ключ удалён, проверьте позицию на Bybit"; }
                    else if (DateTime.UtcNow - t.OpenedUtc > TimeSpan.FromSeconds(30))
                    {
                        var client = Client(account);
                        if ((await client.GetPositionAsync(t.Symbol, ct)).Size > 0) t.Status = "open";
                        else
                        {
                            var pnl = await client.GetClosedPnlAsync(t.Symbol, t.OpenedUtc, ct);
                            if (pnl is null && t.Status == "pending") { t.Status = "failed"; t.Note = "Ордер не исполнен"; }
                            else if (pnl is not null) { t.Pnl = pnl; t.Status = "closed"; t.ClosedUtc = DateTime.UtcNow; }
                        }
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { logger.LogWarning(ex, "Unable to refresh trade {Id}", t.Id); }
        }
        await db.SaveChangesAsync(ct);
    }
}
