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
4. For one-tap sign-in inside Telegram, configure the bot's **Menu Button / Main Mini App** in BotFather with the deployed HTTPS web-app URL. The page then receives Telegram `initData`; the server validates its HMAC using the bot token and signs the user in (creating a Telegram-linked Free profile on first use). A plain `t.me` chat launch without a configured Mini App does not provide `initData` and cannot authenticate the website session by itself.
5. Existing email users can still connect Telegram from **Telegram → Подключить Telegram**. Open the one-time `t.me` link and press **Start**. The code expires after 10 minutes and is stored only as a SHA-256 hash; successful linking consumes it.
6. The bot supports `/start`, `/help`, `/status`, and `/unlink`. Signal notifications are sent to the linked Telegram chat when the scanner delivers a signal.

The bot needs outbound HTTPS access to `api.telegram.org`. For multiple application replicas, run the polling worker on only one replica (or replace polling with a webhook/leader-election arrangement) to avoid competing `getUpdates` consumers. Telegram linking and delivery require the existing PostgreSQL schema; no new database entity is introduced.

## Account onboarding and profile
The public entry flow is now: welcome page → sign-in/registration → first-login plan selection modal → private workspace. Public navigation no longer exposes pricing or a terminal shortcut before authentication. The plan selector is available later from **My profile**, where the current plan, expiry, daily signal usage, total delivered signals, connected exchange-account count, and account creation date are shown.

The initial Free plan selection is persisted through `POST /api/subscription/select` and recorded in `AuditLogs`; no new database table is required. Plus/Prime are displayed as options but are deliberately not activated because no payment provider/checkout integration exists in this project. The API returns a clear conflict response instead of granting a paid plan without payment. Paid plans can still be assigned by an authorized administrator through the existing admin endpoint.

Profile activity currently reports platform usage (signal deliveries and linked exchange accounts), not trading PnL. PnL and win-rate statistics require a persisted execution/trade journal, which is not part of the current data model.

## Персонализация оформления

В разделе «Оформление» доступны пять встроенных тем (тёмная, тёмно-оранжевая, фиолетовая, ледяная и багровая), конструктор собственной палитры с пятью цветовыми параметрами, генератор случайной палитры, сохранение нескольких пользовательских тем, а также импорт и экспорт палитры по коду.

Настройки темы хранятся в localStorage текущего браузера и устройства. Они переживают обновление страницы и перезапуск Render, но пока не синхронизируются между устройствами и браузерами одного пользователя.

## Market Radar API

Authenticated clients can request `GET /api/market/radar`. The endpoint reads Bybit V5 linear tickers and returns liquid USDT perpetual markets grouped into gainers, losers, turnover leaders, and 24-hour range leaders. The endpoint reports its source and update timestamp. It is a market snapshot, not an entry signal or a volatility forecast.

## Backtest safeguards added in V7 hardening

- Train and Test are simulated as separate execution windows; a Train trade cannot remain open into Test.
- Both windows retain prior candles as indicator warm-up context, but trades are only opened and closed inside their own window.
- If stop and target are both touched in one candle, stop is filled first.
- Slippage is applied adversely to both entry and exit fills; taker fees are charged on both filled notionals.
- Monte Carlo and expectancy confidence interval fields are suppressed for fewer than 30 trades. The response includes a reliability flag and explanation.
- The API validates the requested symbol and the supported Train split before fetching history, and returns a gateway error if history is insufficient.

Funding payments, exchange-specific partial fills, liquidation simulation, and intrabar tick execution are not represented by this engine and must not be interpreted as included in its results.
