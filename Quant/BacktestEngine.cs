namespace TradingLegacy.Quant;

public sealed record BacktestTrade(string Symbol,string Side,DateTime EntryUtc,decimal Entry,decimal Exit,decimal R,string ExitReason);
public sealed record BacktestMetrics(int TotalTrades,decimal WinRate,decimal TotalR,decimal ExpectancyR,decimal ProfitFactor,decimal MaxDrawdownR,int MaxConsecutiveLosses,double TStat,double ExpectancyCiLow,double ExpectancyCiHigh,double McDrawdownP50,double McDrawdownP95,double ProbProfit,IReadOnlyList<BacktestTrade> Trades);
public sealed record BacktestResult(BacktestMetrics Train,BacktestMetrics Test);

public sealed class BacktestEngine(MultiTfSmcStrategy strategy)
{
    public BacktestResult Run(string symbol,IReadOnlyList<Candle> d1,IReadOnlyList<Candle> h1,IReadOnlyList<Candle> m15,
        IReadOnlyList<Candle> btcH1,StrategyAddonFlags addons,int trainPercent=70,decimal takerFee=0.00055m,decimal slippage=0.0002m)
    {
        if(trainPercent is not (70 or 80)) throw new ArgumentOutOfRangeException(nameof(trainPercent));
        if(m15.Count<2) return new(Build([]),Build([]));
        var split=(int)(m15.Count*trainPercent/100m);
        var trades=Simulate(symbol,d1,h1,m15,btcH1,addons,takerFee,slippage);
        var cut=m15[Math.Clamp(split,0,m15.Count-1)].Timestamp;
        return new(Build(trades.Where(t=>t.EntryUtc<cut).ToArray()),Build(trades.Where(t=>t.EntryUtc>=cut).ToArray()));
    }
    private List<BacktestTrade> Simulate(string symbol,IReadOnlyList<Candle>d1,IReadOnlyList<Candle>h1,IReadOnlyList<Candle>m15,IReadOnlyList<Candle>btc,StrategyAddonFlags addons,decimal fee,decimal slip)
    {
        var result=new List<BacktestTrade>(); var lastExit=DateTime.MinValue;
        for(int i=40;i<m15.Count-1;i++)
        {
            var now=m15[i].Timestamp; if(now<=lastExit) continue;
            var day=d1.Where(x=>x.Timestamp.AddDays(1)<=now).TakeLast(100).ToArray();
            var hour=h1.Where(x=>x.Timestamp.AddHours(1)<=now).TakeLast(200).ToArray();
            var btcHour=btc.Where(x=>x.Timestamp.AddHours(1)<=now).TakeLast(200).ToArray();
            var window=m15.Take(i+1).TakeLast(200).ToArray();
            var s=strategy.Evaluate(symbol,day,hour,window,btcHour,addons); if(s is null) continue;
            var entryBar=m15[i+1]; var entry=entryBar.Open*(s.Side=="Buy"?1+slip:1-slip);
            var risk=Math.Abs(s.EntryPrice-s.StopLoss); if(risk<=0)continue;
            decimal exit=entry; string why="End"; decimal pnl=0; var exitTime=m15[^1].Timestamp;
            for(int j=i+1;j<m15.Count;j++)
            {
                var c=m15[j]; bool buy=s.Side=="Buy";
                bool sl=buy?c.Low<=s.StopLoss:c.High>=s.StopLoss;
                bool tp=buy?c.High>=s.TakeProfit:c.Low<=s.TakeProfit;
                if(sl){exit=s.StopLoss;why="SL";exitTime=c.Timestamp;break;}
                if(tp){exit=s.TakeProfit;why="TP";exitTime=c.Timestamp;break;}
                if(j==m15.Count-1){exit=c.Close;why="End";}
            }
            var gross=(s.Side=="Buy"?exit-entry:entry-exit)/risk;
            var costs=(entry+exit)*fee/risk+exit*slip/risk; // entry slippage is already in the entry price
            pnl=gross-costs;
            result.Add(new(symbol,s.Side,entryBar.Timestamp,entry,exit,pnl,why)); lastExit=exitTime;
        }
        return result;
    }
    private static BacktestMetrics Build(BacktestTrade[] t)
    {
        var n=t.Length; if(n==0)return new(0,0,0,0,0,0,0,0,0,0,0,0,0,t);
        var vals=t.Select(x=>(double)x.R).ToArray(); var wins=vals.Where(x=>x>0).ToArray(); var losses=vals.Where(x=>x<0).ToArray();
        var mean=vals.Average(); var sd=Math.Sqrt(vals.Sum(x=>(x-mean)*(x-mean))/Math.Max(1,n-1)); var eq=0d;var peak=0d;var dd=0d;var streak=0;var maxStreak=0;
        foreach(var x in vals){eq+=x;peak=Math.Max(peak,eq);dd=Math.Max(dd,peak-eq);streak=x<0?streak+1:0;maxStreak=Math.Max(maxStreak,streak);}
        var rng=new Random(731);var sims=new double[1000];var profitable=0;
        for(int k=0;k<1000;k++){double e=0,p=0,m=0;for(int j=0;j<n;j++){e+=vals[rng.Next(n)];p=Math.Max(p,e);m=Math.Max(m,p-e);}sims[k]=m;if(e>0)profitable++;}
        Array.Sort(sims);var total=vals.Sum();
        return new(n,(decimal)wins.Length/n*100,(decimal)total,(decimal)mean,losses.Length==0?(wins.Length==0?0m:999m):(decimal)(wins.Sum()/Math.Abs(losses.Sum())),
            (decimal)dd,maxStreak,sd==0?0:mean/(sd/Math.Sqrt(n)),(mean-1.96*sd/Math.Sqrt(n)),(mean+1.96*sd/Math.Sqrt(n)),sims[500],sims[950],(double)profitable/1000,t);
    }
}
