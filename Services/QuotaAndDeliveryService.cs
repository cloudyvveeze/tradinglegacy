using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Services;

public sealed class QuotaAndDeliveryService(IDbContextFactory<AppDbContext> dbFactory)
{
    /// <summary>
    /// Атомарная проверка и списание дневного лимита уникальных сигналов (сброс в 00:00 UTC).
    /// Повторная отправка того же сигнала не тратит лимит.
    /// </summary>
    public async Task<(bool Allowed, int Remaining)> TryConsumeSignalQuotaAsync(
        string userId, long signalRecordId, string channel, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var alreadyDelivered = await db.SignalDeliveries
            .AsNoTracking()
            .AnyAsync(d => d.UserId == userId && d.SignalRecordId == signalRecordId, ct);

        var sub = await db.UserSubscriptions
            .Include(s => s.Plan)
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.UserId == userId, ct);

        var entitlements = await db.UserFeatureEntitlements
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.UserId == userId, ct);

        var limit = entitlements?.OverrideUnlimitedSignals == true
            ? -1
            : (sub is { IsActive: true, Plan: not null } ? sub.Plan.DailySignalLimit : 5);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var counter = await db.DailyUsageCounters
            .FirstOrDefaultAsync(c => c.UserId == userId && c.DateUtc == today, ct);

        var used = counter?.UniqueSignalsDelivered ?? 0;

        if (alreadyDelivered)
            return (true, limit < 0 ? -1 : Math.Max(0, limit - used));

        if (limit >= 0 && used >= limit)
            return (false, 0);

        if (counter is null)
        {
            counter = new DailyUsageCounter { UserId = userId, DateUtc = today, UniqueSignalsDelivered = 1 };
            db.DailyUsageCounters.Add(counter);
        }
        else
        {
            counter.UniqueSignalsDelivered += 1;
        }

        db.SignalDeliveries.Add(new SignalDelivery
        {
            UserId = userId,
            SignalRecordId = signalRecordId,
            DeliveryChannel = channel,
            DeliveredUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync(ct);
        var rem = limit < 0 ? -1 : Math.Max(0, limit - counter.UniqueSignalsDelivered);
        return (true, rem);
    }
}
