using Microsoft.AspNetCore.Identity;

namespace TradingLegacy.Data.Models;

public enum TradingMode { INTEST = 0, TEST = 1, LIVE = 2 }
public enum PlanTier { Free = 0, Plus = 1, Prime = 2 }

public sealed class AppUser : IdentityUser
{
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public bool IsBlocked { get; set; }
    public List<UserIdentityLink> Identities { get; set; } = [];
    public UserSubscription? Subscription { get; set; }
    public List<ExchangeAccount> ExchangeAccounts { get; set; } = [];
    public UserStrategySettings? StrategySettings { get; set; }
    public UserRiskSettings? RiskSettings { get; set; }
    public UserTradingSettings? TradingSettings { get; set; }
}

public sealed class UserIdentityLink
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public required string Provider { get; set; } // "Telegram", "Google", etc.
    public required string ProviderUserId { get; set; }
    public string? DisplayName { get; set; }
    public DateTime LinkedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SubscriptionPlan
{
    public int Id { get; set; }
    public PlanTier Tier { get; set; }
    public required string Name { get; set; }
    public decimal PriceRub { get; set; }
    public int DailySignalLimit { get; set; } // -1 = unlimited
    public int MaxExchangeAccounts { get; set; } // -1 = unlimited
    public bool AllowAddons { get; set; }
    public bool AllowLiveMode { get; set; }
}

public sealed class UserSubscription
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public int PlanId { get; set; }
    public SubscriptionPlan? Plan { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresUtc { get; set; }
    public bool IsActive => ExpiresUtc is null || ExpiresUtc > DateTime.UtcNow;
}

public sealed class ExchangeAccount
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public required string Label { get; set; }
    public required string ApiKeyMasked { get; set; }
    public required byte[] ApiKeyEncrypted { get; set; }
    public required byte[] ApiKeySalt { get; set; }
    public required byte[] ApiSecretEncrypted { get; set; }
    public required byte[] ApiSecretSalt { get; set; }
    public bool IsVerified { get; set; }
    public bool IsTestnet { get; set; }
    public string PermissionsSummary { get; set; } = "ReadOnly";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class UserStrategySettings
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public bool MultiTfSmcEnabled { get; set; } = false;
    public decimal MinConfidence { get; set; } = 75m;
    public bool AddonEmaAlignment1H { get; set; }
    public bool AddonRsiFilter { get; set; }
    public bool AddonAtrVolatility { get; set; }
    public bool AddonCandleQuality { get; set; }
}

public sealed class UserRiskSettings
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public bool AutoRiskEnabled { get; set; } = true;
    public decimal RiskPercent { get; set; } = 1.0m;
    public decimal ReferenceBalanceUsdt { get; set; } = 1000m;
    public string Speed { get; set; } = "auto"; // low | medium | high | auto
}

// Stored in PostgreSQL so it survives redeploys (container files do not).
public sealed class UserAvatar
{
    public required string UserId { get; set; }
    public required byte[] Data { get; set; }
    public required string ContentType { get; set; }
    public long Version { get; set; }
}

public sealed class UserTradingSettings
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public TradingMode Mode { get; set; } = TradingMode.INTEST;
    public bool ExecutionAdapterReady { get; set; } = false;
}

public sealed class UserFeatureEntitlements
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public bool OverrideUnlimitedSignals { get; set; }
    public bool OverrideLiveAccess { get; set; }
}

public sealed class SignalRecord
{
    public long Id { get; set; }
    public required string SignalUid { get; set; } // Unique hash for deduplication
    public required string Symbol { get; set; }
    public required string Side { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal StopLoss { get; set; }
    public decimal TakeProfit { get; set; }
    public int Confidence { get; set; }
    public required string Rank { get; set; }
    public required string StrategyName { get; set; }
    public required string Reason { get; set; }
    public string Status { get; set; } = "ACTIVE";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class SignalDelivery
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public long SignalRecordId { get; set; }
    public SignalRecord? Signal { get; set; }
    public DateTime DeliveredUtc { get; set; } = DateTime.UtcNow;
    public string DeliveryChannel { get; set; } = "Web";
}

public sealed class DailyUsageCounter
{
    public long Id { get; set; }
    public required string UserId { get; set; }
    public DateOnly DateUtc { get; set; }
    public int UniqueSignalsDelivered { get; set; }
}

public sealed class AuditLog
{
    public long Id { get; set; }
    public string? ActorUserId { get; set; }
    public required string Action { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
