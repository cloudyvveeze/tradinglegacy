# TradingLegacy Platform

.NET 9 Minimal API, ASP.NET Core Identity, PostgreSQL, Bybit V5 public market data, MultiTfSmcStrategy.

## Required configuration
Set `ConnectionStrings__DefaultConnection`, `Security__MasterKey` (32+ random characters), and optionally `AdminSeed__Email` / `AdminSeed__Password` through environment variables/secrets. Never commit production credentials. Configure TLS at the hosting proxy. The reset-password endpoint issues tokens; production email delivery must be connected to an SMTP/provider before enabling customer password recovery. In Development only, the reset token is returned for testing.

## Build
`dotnet restore TradingLegacy.csproj && dotnet publish TradingLegacy.csproj -c Release`

The included project has not been compiled in this execution environment because the .NET SDK is unavailable here. Run restore/build and apply an EF Core migration against a backup before production deployment. `EnsureCreated` is retained from the starter project and does not upgrade an existing schema; use migrations for schema evolution.

## Backtest assumptions
Backtest fills at the next 15m open, uses conservative stop-first intrabar handling, applies configurable default taker fees and slippage in R, and reports train/test metrics. Treat the current engine as a research baseline: validate fee schedules, exchange execution semantics, candle boundaries, and statistical robustness before live use.

## Telegram bot connection
1. Create a bot with `@BotFather` and copy its HTTP API token.
2. Set the production environment variables `Telegram__BotToken=<token>` and `Telegram__BotUsername=<bot_username_without_at>` (for example `tradinglegacy_bot`). Never put the real token in source control or expose it to the browser.
3. Deploy/restart the app. The hosted `TelegramBotWorker` starts long polling automatically when a token is configured. Do not configure a webhook for the same bot while long polling is enabled.
4. Sign in to TradingLegacy → Telegram → **Подключить Telegram**. Open the one-time `t.me` link and press **Start**. The code expires after 10 minutes and is stored only as a SHA-256 hash in the audit table; successful linking consumes it.
5. The bot supports `/start`, `/help`, `/status`, and `/unlink`. The user can also unlink from the web cabinet. Signal notifications are sent to the linked Telegram chat when the scanner delivers a signal.

The bot needs outbound HTTPS access to `api.telegram.org`. For multiple application replicas, run the polling worker on only one replica (or replace polling with a webhook/leader-election arrangement) to avoid competing `getUpdates` consumers. Telegram linking and delivery require the existing PostgreSQL schema; no new database entity is introduced.
