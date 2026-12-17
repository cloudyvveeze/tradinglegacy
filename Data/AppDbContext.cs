using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace TradingLegacy.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<UserIdentityLink> UserIdentities => Set<UserIdentityLink>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<ExchangeAccount> ExchangeAccounts => Set<ExchangeAccount>();
    public DbSet<UserStrategySettings> UserStrategySettings => Set<UserStrategySettings>();
    public DbSet<UserRiskSettings> UserRiskSettings => Set<UserRiskSettings>();
    public DbSet<UserTradingSettings> UserTradingSettings => Set<UserTradingSettings>();
    public DbSet<UserFeatureEntitlements> UserFeatureEntitlements => Set<UserFeatureEntitlements>();
    public DbSet<SignalRecord> Signals => Set<SignalRecord>();
    public DbSet<SignalDelivery> SignalDeliveries => Set<SignalDelivery>();
    public DbSet<DailyUsageCounter> DailyUsageCounters => Set<DailyUsageCounter>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Trade> Trades => Set<Trade>();
    public DbSet<PaymentRequest> PaymentRequests => Set<PaymentRequest>();
    public DbSet<UserAvatar> UserAvatars => Set<UserAvatar>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Trade>().HasIndex(x => new { x.UserId, x.SignalRecordId }).IsUnique();
        builder.Entity<UserAvatar>().HasKey(x => x.UserId);

        builder.Entity<UserIdentityLink>()
            .HasIndex(x => new { x.Provider, x.ProviderUserId })
            .IsUnique();

        builder.Entity<SignalRecord>()
            .HasIndex(x => x.SignalUid)
            .IsUnique();

        builder.Entity<SignalDelivery>()
            .HasIndex(x => new { x.UserId, x.SignalRecordId })
            .IsUnique();

        builder.Entity<DailyUsageCounter>()
            .HasIndex(x => new { x.UserId, x.DateUtc })
            .IsUnique();
    }
}
