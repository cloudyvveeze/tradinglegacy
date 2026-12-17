using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Workers;

/// <summary>Telegram Bot API long-polling worker. Supports /start link-code, /help, /status and /unlink.</summary>
public sealed class TelegramBotWorker(
    IHttpClientFactory clients,
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<TelegramBotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = configuration["Telegram:BotToken"];
        if (string.IsNullOrWhiteSpace(token))
        {
            logger.LogInformation("Telegram bot polling disabled: Telegram:BotToken is not configured.");
            return;
        }

        var http = clients.CreateClient();
        http.Timeout = TimeSpan.FromSeconds(40);
        var baseUrl = $"https://api.telegram.org/bot{token}/";
        long offset = 0;
        // Long polling does not work while a webhook is set on the bot.
        try { using var cleared = await http.GetAsync(baseUrl + "deleteWebhook", stoppingToken); }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { logger.LogWarning(ex, "Unable to clear Telegram webhook."); }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var response = await http.GetAsync($"{baseUrl}getUpdates?timeout=25&offset={offset}&allowed_updates=%5B%22message%22%5D", stoppingToken);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(stoppingToken));
                if (!json.RootElement.TryGetProperty("ok", out var ok) || !ok.GetBoolean()) continue;
                if (!json.RootElement.TryGetProperty("result", out var updates)) continue;
                foreach (var update in updates.EnumerateArray())
                {
                    if (update.TryGetProperty("update_id", out var updateId)) offset = updateId.GetInt64() + 1;
                    if (!update.TryGetProperty("message", out var message) || !message.TryGetProperty("text", out var textNode)) continue;
                    var chat = message.GetProperty("chat");
                    if (chat.TryGetProperty("type", out var chatType) && chatType.GetString() != "private") continue;
                    var chatId = chat.GetProperty("id").GetInt64();
                    var text = textNode.GetString()?.Trim() ?? "";
                    var firstName = message.TryGetProperty("from", out var from) && from.TryGetProperty("first_name", out var first) ? first.GetString() : null;
                    var username = message.TryGetProperty("from", out from) && from.TryGetProperty("username", out var un) ? un.GetString() : null;
                    await HandleMessageAsync(chatId, text, firstName, username, http, baseUrl, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Telegram polling failed; retrying shortly.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task HandleMessageAsync(long chatId, string text, string? firstName, string? username,
        HttpClient http, string baseUrl, CancellationToken ct)
    {
        var parts = text.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var command = parts.ElementAtOrDefault(0)?.Split('@')[0].ToLowerInvariant();
        var reply = "Команды: /start CODE — привязать аккаунт TradingLegacy; /status — статус; /unlink — отвязать.";

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (command == "/start" && parts.Length == 2)
        {
            var code = parts[1].Trim();
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(code))).ToLowerInvariant();
            var pending = await db.AuditLogs.FirstOrDefaultAsync(x => x.Action == "telegram.link.pending" && x.Details == hash && x.CreatedUtc >= DateTime.UtcNow.AddMinutes(-10), ct);
            if (pending?.ActorUserId is null) reply = "Ссылка недействительна или истекла. Создайте новую привязку в личном кабинете TradingLegacy.";
            else
            {
                var existing = await db.UserIdentities.FirstOrDefaultAsync(x => x.Provider == "Telegram" && x.ProviderUserId == chatId.ToString(), ct);
                var linkedToAnother = existing is not null && existing.UserId != pending.ActorUserId;
                if (linkedToAnother) reply = "Этот Telegram уже привязан к другому аккаунту TradingLegacy. Сначала отвяжите его там.";
                else
                {
                    if (existing is null)
                        db.UserIdentities.Add(new UserIdentityLink { UserId = pending.ActorUserId, Provider = "Telegram", ProviderUserId = chatId.ToString(), DisplayName = string.IsNullOrWhiteSpace(username) ? (firstName ?? "Telegram") : "@" + username });
                    else existing.DisplayName = string.IsNullOrWhiteSpace(username) ? (firstName ?? "Telegram") : "@" + username;
                    db.AuditLogs.Remove(pending);
                    db.AuditLogs.Add(new AuditLog { ActorUserId = pending.ActorUserId, Action = "telegram.link.completed", Details = "Telegram account linked" });
                    await db.SaveChangesAsync(ct);
                    reply = "Готово! Telegram успешно привязан к TradingLegacy. Теперь сюда будут приходить ваши сигналы.";
                }
            }
        }
        else if (command == "/status")
        {
            var linked = await db.UserIdentities.AnyAsync(x => x.Provider == "Telegram" && x.ProviderUserId == chatId.ToString(), ct);
            reply = linked ? "Ваш Telegram привязан к TradingLegacy." : "Telegram пока не привязан. Откройте личный кабинет TradingLegacy → Telegram → Подключить.";
        }
        else if (command == "/unlink")
        {
            var identity = await db.UserIdentities.FirstOrDefaultAsync(x => x.Provider == "Telegram" && x.ProviderUserId == chatId.ToString(), ct);
            if (identity is null) reply = "Этот Telegram не привязан.";
            else
            {
                db.UserIdentities.Remove(identity);
                db.AuditLogs.Add(new AuditLog { ActorUserId = identity.UserId, Action = "telegram.unlink.bot", Details = "Unlinked by Telegram command" });
                await db.SaveChangesAsync(ct);
                reply = "Telegram отвязан. Уведомления больше отправляться не будут.";
            }
        }
        else if (command == "/start") reply = "Добро пожаловать в TradingLegacy! Для привязки используйте кнопку «Подключить Telegram» в личном кабинете.";

        try
        {
            using var sent = await http.PostAsJsonAsync(baseUrl + "sendMessage", new { chat_id = chatId, text = reply }, ct);
            sent.EnsureSuccessStatusCode();
        }
        catch (Exception ex) { logger.LogWarning(ex, "Unable to reply to Telegram chat {ChatId}", chatId); }
    }
}
