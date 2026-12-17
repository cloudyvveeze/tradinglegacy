using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Endpoints;

public sealed record ModeDto(string Mode, bool Confirm = false);
public sealed record PayDto(PlanTier Tier);

public static class TradingEndpoints
{
    public static void MapTradingAndBilling(this WebApplication app)
    {
        static string Uid(ClaimsPrincipal p) => p.FindFirstValue(ClaimTypes.NameIdentifier)!;
        static IResult Bad(string error) => Results.BadRequest(new { error });

        app.MapPost("/api/settings/mode", async (ModeDto r, ClaimsPrincipal p, AppDbContext db, TradeExecutor executor, CancellationToken ct) =>
        {
            var id = Uid(p);
            if (r.Mode is not ("INTEST" or "TEST" or "LIVE")) return Bad("Неизвестный режим");
            var mode = Enum.Parse<TradingMode>(r.Mode);
            if (mode == TradingMode.LIVE)
            {
                if (!r.Confirm) return Bad("Подтвердите торговлю на реальные деньги");
                if (!await executor.CanUseLiveAsync(id, ct)) return Bad("LIVE доступен на тарифах Plus и Prime");
            }
            if (mode != TradingMode.INTEST)
            {
                var testnet = mode == TradingMode.TEST;
                if (!await db.ExchangeAccounts.AnyAsync(x => x.UserId == id && x.IsVerified && x.IsTestnet == testnet && x.PermissionsSummary == "ContractTrade", ct))
                    return Bad(testnet ? "Сначала подключите Testnet-ключ Bybit с правом торговли" : "Сначала подключите боевой ключ Bybit с правом торговли");
            }
            var s = await db.UserTradingSettings.FirstOrDefaultAsync(x => x.UserId == id, ct);
            if (s is null) { s = new UserTradingSettings { UserId = id }; db.UserTradingSettings.Add(s); }
            s.Mode = mode;
            db.AuditLogs.Add(new AuditLog { ActorUserId = id, Action = "trading.mode", Details = r.Mode });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { mode = r.Mode });
        }).RequireAuthorization();

        app.MapGet("/api/trades", async (ClaimsPrincipal p, AppDbContext db) =>
        {
            var id = Uid(p);
            var rows = await db.Trades.AsNoTracking().Where(x => x.UserId == id).OrderByDescending(x => x.Id).Take(50).ToListAsync();
            return Results.Ok(rows.Select(x => new { mode = x.Mode.ToString(), x.Symbol, x.Side, x.Qty, x.EntryPrice, x.Status, x.Pnl, x.Note, x.OpenedUtc }));
        }).RequireAuthorization();

        app.MapGet("/api/billing/info", async (ClaimsPrincipal p, AppDbContext db, IConfiguration cfg) =>
        {
            var id = Uid(p);
            var pending = await db.PaymentRequests.AsNoTracking().Where(x => x.UserId == id && x.Status == "pending")
                .Select(x => new { tier = (int)x.Tier, x.AmountRub }).FirstOrDefaultAsync();
            return Results.Ok(new { phone = cfg["PAY_PHONE"], pending });
        }).RequireAuthorization();

        app.MapPost("/api/billing/request", async (PayDto r, ClaimsPrincipal p, AppDbContext db, IConfiguration cfg) =>
        {
            var id = Uid(p);
            if (string.IsNullOrWhiteSpace(cfg["PAY_PHONE"])) return Bad("Реквизиты оплаты не настроены, напишите администратору");
            if (r.Tier is not (PlanTier.Plus or PlanTier.Prime)) return Bad("Тариф не найден");
            if (await db.PaymentRequests.AnyAsync(x => x.UserId == id && x.Status == "pending")) return Bad("Ваша заявка уже на проверке");
            var plan = await db.SubscriptionPlans.SingleAsync(x => x.Tier == r.Tier);
            db.PaymentRequests.Add(new PaymentRequest { UserId = id, Tier = r.Tier, AmountRub = plan.PriceRub });
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        }).RequireAuthorization();

        var admin = app.MapGroup("/api/admin/payments").RequireAuthorization(x => x.RequireRole("SuperAdmin"));
        admin.MapGet("", async (AppDbContext db) => Results.Ok(await (
            from r in db.PaymentRequests join u in db.Users on r.UserId equals u.Id
            where r.Status == "pending" orderby r.Id
            select new { r.Id, u.Email, tier = (int)r.Tier, r.AmountRub, r.CreatedUtc }).ToListAsync()));

        admin.MapPost("/{id:long}/{decision}", async (long id, string decision, ClaimsPrincipal p, AppDbContext db) =>
        {
            if (decision is not ("approve" or "reject")) return Results.NotFound();
            var r = await db.PaymentRequests.FirstOrDefaultAsync(x => x.Id == id && x.Status == "pending");
            if (r is null) return Results.NotFound();
            r.Status = decision == "approve" ? "approved" : "rejected";
            if (decision == "approve")
            {
                var plan = await db.SubscriptionPlans.SingleAsync(x => x.Tier == r.Tier);
                var sub = await db.UserSubscriptions.FirstOrDefaultAsync(x => x.UserId == r.UserId);
                if (sub is null) { sub = new UserSubscription { UserId = r.UserId, PlanId = plan.Id, ExpiresUtc = DateTime.UtcNow }; db.UserSubscriptions.Add(sub); }
                var from = sub.PlanId == plan.Id && sub.ExpiresUtc is { } e && e > DateTime.UtcNow ? e : DateTime.UtcNow;
                sub.PlanId = plan.Id; sub.StartedUtc = DateTime.UtcNow; sub.ExpiresUtc = from.AddDays(30);
            }
            db.AuditLogs.Add(new AuditLog { ActorUserId = Uid(p), Action = "billing." + decision, Details = $"Request={id}" });
            await db.SaveChangesAsync();
            return Results.Ok(new { ok = true });
        });
    }
}
