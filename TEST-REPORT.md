# TradingLegacy V7 — Test report

Date: 2026-12-19

## Source review

Reviewed the uploaded project archive and its principal application, data, exchange, worker, strategy, backtest, and web UI files. The project is an ASP.NET Core .NET 9 Minimal API application using ASP.NET Core Identity, Entity Framework Core with PostgreSQL/Npgsql, Bybit V5 public/private API clients, Telegram.Bot, and a single-page frontend in `wwwroot/index.html`.

## Changes made

1. Backtest Train/Test isolation: each partition now runs as its own execution window. Trades opened in Train cannot be carried into Test, while earlier candles remain available for indicator warm-up.
2. Conservative fills: stop-loss takes precedence when both stop and take-profit are touched in one OHLC candle.
3. Cost model: adverse slippage is applied to both entry and exit; taker fees are charged on both actual filled notionals.
4. Statistical safeguards: expectancy confidence intervals and bootstrap Monte Carlo outputs are withheld for samples below 30 trades, with an explicit reliability flag and note in the API result.
5. Backtest request validation: symbol format and supported train split are validated; insufficient historical data returns a clear 502 response.
6. Market Radar data endpoint: authenticated `GET /api/market/radar` returns live Bybit linear USDT ticker snapshots grouped by gainers, losers, turnover and 24-hour range.
7. README updated with endpoint behavior and model limitations.

## Validation performed

- ZIP contents extracted and source tree reviewed.
- Structural delimiter checks passed for the modified C# files.
- Full .NET build and automated integration tests were **not run**: the execution environment does not contain the .NET SDK (`dotnet: command not found`).

## Known limitations — not claimed as implemented

- No EF Core schema changes or migrations were introduced.
- Backtest still does not model funding payments, partial fills, liquidation, order-book impact, or tick-level intrabar execution.
- Strategy Intelligence, Walk-Forward optimization, configurable Monte Carlo target probabilities, persistent dashboard layout, full Trading Journal, Portfolio Risk Radar, Event Shield, and AI Copilot are not fully implemented in this code pass.
- The Market Radar endpoint is implemented, but a dedicated complete frontend page and user-managed watchlists are not claimed as complete.
- Production deployment and live Bybit/Telegram integration were not exercised from this environment.

## Deployment caution

Do not enable LIVE trading based solely on this source review. Run `dotnet restore` and `dotnet publish -c Release`, apply any required database migration only after a backup, and verify INTEST/TEST first on the deployed Render service. No live orders were sent and no user credentials or real trading settings were modified.
