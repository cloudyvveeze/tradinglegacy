namespace TradingLegacy.Quant;

public sealed record BacktestTrade(string Symbol,string Side,DateTime EntryUtc,decimal Entry,decimal Exit,decimal R,string ExitReason);
public sealed record BacktestMetrics(int TotalTrades,decimal WinRate,decimal TotalR,decimal ExpectancyR,decimal ProfitFactor,decimal MaxDrawdownR,int MaxConsecutiveLosses,double TStat,double ExpectancyCiLow,double ExpectancyCiHigh,double McDrawdownP50,double McDrawdownP95,double ProbProfit,IReadOnlyList<BacktestTrade> Trades,bool StatisticallyReliable,string StatisticalNote);
public sealed record BacktestResult(BacktestMetrics Train,BacktestMetrics Test);

public sealed class BacktestEngine(MultiTfSmcStrategy strategy)
{
    public BacktestResult Run(string symbol,IReadOnlyList<Candle> d1,IReadOnlyList<Candle> h1,IReadOnlyList<Candle> m15,
        IReadOnlyList<Candle> btcH1,StrategyAddonFlags addons,int trainPercent=70,decimal takerFee=0.00055m,decimal slippage=0.0002m)
    {
        if(trainPercent is not (70 or 80)) throw new ArgumentOutOfRangeException(nameof(trainPercent));
        if(takerFee < 0m || slippage < 0m || takerFee > 0.02m || slippage > 0.02m)
            throw new ArgumentOutOfRangeException(nameof(takerFee), "Fee and slippage must be between 0 and 2%.");
        if(m15.Count < 82) return new(Build([]),Build([]));
        var split=Math.Clamp((int)(m15.Count*trainPercent/100m), 41, m15.Count-2);
        // Both segments are simulated independently. A position opened in Train cannot leak into Test.
        var train=Simulate(symbol,d1,h1,m15,btcH1,addons,takerFee,slippage,40,split-2,split-1);
        var test=Simulate(symbol,d1,h1,m15,btcH1,addons,takerFee,slippage,split,m15.Count-2,m15.Count-1);
        return new(Build(train.ToArray()),Build(test.ToArray()));
    }

    private List<BacktestTrade> Simulate(string symbol,IReadOnlyList<Candle>d1,IReadOnlyList<Candle>h1,IReadOnlyList<Candle>m15,
        IReadOnlyList<Candle>btc,StrategyAddonFlags addons,decimal fee,decimal slip,int firstSignalIndex,int lastSignalIndex,int lastExecutionIndex)
    {
        var result=new List<BacktestTrade>(); var lastExit=DateTime.MinValue;
        for(int i=firstSignalIndex;i<=lastSignalIndex;i++)
        {
            var now=m15[i].Timestamp; if(now<=lastExit) continue;
            var day=d1.Where(x=>x.Timestamp.AddDays(1)<=now).TakeLast(100).ToArray();
            var hour=h1.Where(x=>x.Timestamp.AddHours(1)<=now).TakeLast(200).ToArray();
            var btcHour=btc.Where(x=>x.Timestamp.AddHours(1)<=now).TakeLast(200).ToArray();
            var window=m15.Take(i+1).TakeLast(200).ToArray();
            var signal=strategy.Evaluate(symbol,day,hour,window,btcHour,addons); if(signal is null) continue;
            var entryBar=m15[i+1]; var buy=signal.Side=="Buy";
            var entry=entryBar.Open*(buy?1m+slip:1m-slip);
            var risk=Math.Abs(signal.EntryPrice-signal.StopLoss); if(risk<=0m)continue;
            decimal rawExit=entryBar.Close; string reason="End"; var exitTime=entryBar.Timestamp;
            for(int j=i+1;j<=lastExecutionIndex;j++)
            {
                var c=m15[j];
                var hitStop=buy?c.Low<=signal.StopLoss:c.High>=signal.StopLoss;
                var hitTarget=buy?c.High>=signal.TakeProfit:c.Low<=signal.TakeProfit;
                // Conservative intrabar policy: if both levels trade in one candle, stop wins.
                if(hitStop){rawExit=signal.StopLoss;reason="SL";exitTime=c.Timestamp;break;}
                if(hitTarget){rawExit=signal.TakeProfit;reason="TP";exitTime=c.Timestamp;break;}
                rawExit=c.Close; exitTime=c.Timestamp;
            }
            // Apply adverse exit slippage and fees to both legs, using actual filled prices.
            var exit=rawExit*(buy?1m-slip:1m+slip);
            var gross=(buy?exit-entry:entry-exit)/risk;
            var fees=(entry+exit)*fee/risk;
            var net=gross-fees;
            result.Add(new(symbol,signal.Side,entryBar.Timestamp,entry,exit,net,reason));
            lastExit=exitTime;
        }
        return result;
    }
    private static BacktestMetrics Build(BacktestTrade[] t)
    {
        var n=t.Length; if(n==0)return new(0,0,0,0,0,0,0,0,0,0,0,0,0,t,false,"No trades: statistical metrics are unavailable.");
        var vals=t.Select(x=>(double)x.R).ToArray(); var wins=vals.Where(x=>x>0).ToArray(); var losses=vals.Where(x=>x<0).ToArray();
        var mean=vals.Average(); var sd=Math.Sqrt(vals.Sum(x=>(x-mean)*(x-mean))/Math.Max(1,n-1)); var eq=0d;var peak=0d;var dd=0d;var streak=0;var maxStreak=0;
        foreach(var x in vals){eq+=x;peak=Math.Max(peak,eq);dd=Math.Max(dd,peak-eq);streak=x<0?streak+1:0;maxStreak=Math.Max(maxStreak,streak);}
        var reliable=n>=30; double p50=0,p95=0,probProfit=0,ciLow=0,ciHigh=0;
        if(reliable)
        {
            var rng=new Random(731);var sims=new double[1000];var profitable=0;
            for(int k=0;k<1000;k++){double e=0,p=0,m=0;for(int j=0;j<n;j++){e+=vals[rng.Next(n)];p=Math.Max(p,e);m=Math.Max(m,p-e);}sims[k]=m;if(e>0)profitable++;}
            Array.Sort(sims);p50=sims[500];p95=sims[950];probProfit=(double)profitable/1000;
            ciLow=mean-1.96*sd/Math.Sqrt(n);ciHigh=mean+1.96*sd/Math.Sqrt(n);
        }
        var total=vals.Sum();
        return new(n,(decimal)wins.Length/n*100,(decimal)total,(decimal)mean,losses.Length==0?(wins.Length==0?0m:999m):(decimal)(wins.Sum()/Math.Abs(losses.Sum())),
            (decimal)dd,maxStreak,reliable&&sd>0?mean/(sd/Math.Sqrt(n)):0,ciLow,ciHigh,p50,p95,probProfit,t,reliable,
            reliable?"Bootstrap estimates are descriptive, not a forecast.":"Fewer than 30 trades: confidence intervals and Monte Carlo probabilities are suppressed.");
    }
}
