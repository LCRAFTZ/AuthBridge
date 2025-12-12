namespace AuthBridge.Core.Models;

public class AccountInfo
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Provider { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public AccountStatus Status { get; set; } = AccountStatus.Disconnected;
    public DateTime? LastUsed { get; set; }
    public DateTime? TokenExpiry { get; set; }
    public DateTime? RateLimitedUntil { get; set; }
    public int RequestCount { get; set; }
    public int ErrorCount { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; } = 0;
}

public enum AccountStatus
{
    Disconnected,
    Connecting,
    Connected,
    RateLimited,
    Error,
    Expired
}

public class ProviderStatus
{
    public string Provider { get; set; } = string.Empty;
    public int TotalAccounts { get; set; }
    public int ActiveAccounts { get; set; }
    public int RateLimitedAccounts { get; set; }
    public bool IsAvailable => ActiveAccounts > 0;
}