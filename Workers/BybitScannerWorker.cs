using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http;

namespace TradingLegacy.Workers;

public sealed class BybitScannerWorker(IServiceScopeFactory scopes,BybitPublicMarketClient market,MultiTfSmcStrategy strategy,
    IHttpClientFactory clients,IConfiguration config,ILogger<BybitScannerWorker> logger) : BackgroundService
{
    private static readonly string[] Symbols=["BTCUSDT","ETHUSDT","SOLUSDT","BNBUSDT","XRPUSDT","ADAUSDT","LINKUSDT","AVAXUSDT","DOTUSDT","LTCUSDT","BCHUSDT","TRXUSDT","UNIUSDT","AAVEUSDT"];
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested){try{await using(var scope=scopes.CreateAsyncScope())await scope.ServiceProvider.GetRequiredService<TradeExecutor>().RefreshAsync(stoppingToken);await Scan(stoppingToken);}catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}catch(Exception ex){logger.LogError(ex,"Scanner cycle failed");}await Task.Delay(TimeSpan.FromMinutes(1),stoppingToken);}
    }
    private async Task Scan(CancellationToken ct)
    {
        var btc=await market.GetKlinesAsync("BTCUSDT","60",200,null,ct);
        foreach(var symbol in Symbols)
        {
            try
            {
            var d=await market.GetKlinesAsync(symbol,"D",100,null,ct);var h=await market.GetKlinesAsync(symbol,"60",200,null,ct);var m=await market.GetKlinesAsync(symbol,"15",200,null,ct);
            await using var scope=scopes.CreateAsyncScope();var sp=scope.ServiceProvider;var db=sp.GetRequiredService<AppDbContext>();
            var quota=sp.GetRequiredService<QuotaAndDeliveryService>();
            var users=await db.Users.Include(x=>x.StrategySettings).Include(x=>x.Subscription).ThenInclude(x=>x!.Plan).Include(x=>x.Identities).Include(x=>x.RiskSettings)
                .Where(x=>x.StrategySettings!=null&&x.StrategySettings.MultiTfSmcEnabled&&!x.IsBlocked).ToListAsync(ct);
            foreach(var user in users)
            {
                var st=user.StrategySettings!;var rs=user.RiskSettings??new UserRiskSettings{UserId=user.Id};var allow=user.Subscription is {IsActive:true,Plan.AllowAddons:true};
                var addons=new StrategyAddonFlags(allow&&st.AddonEmaAlignment1H,allow&&st.AddonRsiFilter,allow&&st.AddonAtrVolatility,allow&&st.AddonCandleQuality,rs.Speed);
                var candidate=strategy.Evaluate(symbol,d.ToArray(),h.ToArray(),m.ToArray(),btc.ToArray(),addons);
                if(candidate is null||candidate.Confidence<st.MinConfidence)continue;
                var uid=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{symbol}|{candidate.Side}|{candidate.CandleCloseUtc:O}|{candidate.EntryPrice}"))).ToLowerInvariant();
                var signal=await db.Signals.FirstOrDefaultAsync(x=>x.SignalUid==uid,ct);
                if(signal is null){signal=new SignalRecord{SignalUid=uid,Symbol=symbol,Side=candidate.Side,EntryPrice=candidate.EntryPrice,StopLoss=candidate.StopLoss,TakeProfit=candidate.TakeProfit,Confidence=candidate.Confidence,Rank=candidate.Rank,StrategyName="MultiTfSmcStrategy",Reason=candidate.Reason,CreatedUtc=candidate.CandleCloseUtc};db.Signals.Add(signal);await db.SaveChangesAsync(ct);}
                if(await db.SignalDeliveries.AnyAsync(x=>x.UserId==user.Id&&x.SignalRecordId==signal.Id,ct))continue;
                var consumed=await quota.TryConsumeSignalQuotaAsync(user.Id,signal.Id,"Web",ct);if(!consumed.Allowed)continue;
                var execution=await sp.GetRequiredService<TradeExecutor>().ExecuteAsync(user,signal,ct);
                var telegram=user.Identities.FirstOrDefault(x=>x.Provider=="Telegram")?.ProviderUserId;
                var token=config["Telegram:BotToken"];
                if(!string.IsNullOrWhiteSpace(token)&&!string.IsNullOrWhiteSpace(telegram))
                {
                    try{var size=AutoRiskService.Calculate(rs.ReferenceBalanceUsdt,rs.RiskPercent,rs.Speed,candidate.EntryPrice,candidate.StopLoss);var payload=JsonSerializer.Serialize(new{chat_id=telegram,text=$"{symbol} {candidate.Side}\nEntry: {candidate.EntryPrice}\nSL: {candidate.StopLoss}\nTP: {candidate.TakeProfit}\nОбъём: {size.PositionSizeUnits} ({size.NotionalValueUsdt} USDT)\nРиск: {size.RiskAmountUsdt} USDT ({size.RiskPercent}%)\n{execution}\n{candidate.Reason}"});using var content=new StringContent(payload,Encoding.UTF8,"application/json");var response=await clients.CreateClient().PostAsync($"https://api.telegram.org/bot{token}/sendMessage",content,ct);response.EnsureSuccessStatusCode();}
                    catch(Exception ex){logger.LogWarning(ex,"Telegram delivery failed for user {UserId}",user.Id);}
                }
            }
            }
            catch(Exception ex) when(!ct.IsCancellationRequested){logger.LogWarning(ex,"Scan failed for {Symbol}",symbol);}
        }
    }
}
