using System.Text.Json;
using AuthBridge.Core.Configuration;
using AuthBridge.Core.Models;

namespace AuthBridge.Core.Services;

public class AccountManager
{
    private readonly string _accountsPath;
    private readonly List<AccountInfo> _accounts = new();
    private readonly object _lock = new();
    private int _currentIndex = 0;
    private const int RateLimitCooldownMinutes = 15;

    public event EventHandler<AccountInfo>? AccountStatusChanged;

    public AccountManager(string? customPath = null)
    {
        _accountsPath = customPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AuthBridge",
            "accounts.json");
        
        var dir = Path.GetDirectoryName(_accountsPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        Load();
    }

    public IReadOnlyList<AccountInfo> GetAccounts() => _accounts.AsReadOnly();

    public IEnumerable<AccountInfo> GetAccountsByProvider(string provider)
    {
        lock (_lock)
        {
            return _accounts.Where(a => a.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    public AccountInfo? GetNextAvailableAccount(string provider, LoadBalanceStrategy strategy = LoadBalanceStrategy.RoundRobin)
    {
        return GetNextAvailableAccount(provider, strategy, null);
    }

    public AccountInfo? GetNextAvailableAccount(string provider, LoadBalanceStrategy strategy, HashSet<string>? excludeAccountIds)
    {
        lock (_lock)
        {
            ClearExpiredRateLimits();
            
            var available = _accounts
                .Where(a => a.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase) 
                         && a.IsEnabled 
                         && (a.Status == AccountStatus.Connected)
                         && (excludeAccountIds == null || !excludeAccountIds.Contains(a.Id))
                         && (!a.RateLimitedUntil.HasValue || a.RateLimitedUntil.Value <= DateTime.UtcNow))
                .ToList();

            if (!available.Any())
                return null;

            return strategy switch
            {
                LoadBalanceStrategy.RoundRobin => GetRoundRobin(available),
                LoadBalanceStrategy.LeastUsed => available.OrderBy(a => a.RequestCount).First(),
                LoadBalanceStrategy.Priority => available.OrderByDescending(a => a.Priority).First(),
                LoadBalanceStrategy.Random => available[Random.Shared.Next(available.Count)],
                _ => GetRoundRobin(available)
            };
        }
    }

    private void ClearExpiredRateLimits()
    {
        var now = DateTime.UtcNow;
        foreach (var account in _accounts)
        {
            if (account.Status == AccountStatus.RateLimited && 
                account.RateLimitedUntil.HasValue && 
                account.RateLimitedUntil.Value <= now)
            {
                account.Status = AccountStatus.Connected;
                account.RateLimitedUntil = null;
                AccountStatusChanged?.Invoke(this, account);
            }
        }
    }

    private AccountInfo GetRoundRobin(List<AccountInfo> available)
    {
        _currentIndex = (_currentIndex + 1) % available.Count;
        return available[_currentIndex];
    }

    public AccountInfo AddAccount(string provider, string displayName, string email = "")
    {
        var account = new AccountInfo
        {
            Provider = provider,
            DisplayName = displayName,
            Email = email,
            Status = AccountStatus.Disconnected
        };

        lock (_lock)
        {
            _accounts.Add(account);
            Save();
        }

        return account;
    }

    public void UpdateAccountStatus(string accountId, AccountStatus status)
    {
        lock (_lock)
        {
            var account = _accounts.FirstOrDefault(a => a.Id == accountId);
            if (account != null)
            {
                account.Status = status;
                if (status == AccountStatus.RateLimited)
                {
                    account.RateLimitedUntil = DateTime.UtcNow.AddMinutes(RateLimitCooldownMinutes);
                }
                else if (status == AccountStatus.Connected)
                {
                    account.RateLimitedUntil = null;
                }
                Save();
                AccountStatusChanged?.Invoke(this, account);
            }
        }
    }

    public void MarkAccountRateLimited(string accountId, int cooldownMinutes = 0)
    {
        lock (_lock)
        {
            var account = _accounts.FirstOrDefault(a => a.Id == accountId);
            if (account != null)
            {
                account.Status = AccountStatus.RateLimited;
                account.RateLimitedUntil = DateTime.UtcNow.AddMinutes(cooldownMinutes > 0 ? cooldownMinutes : RateLimitCooldownMinutes);
                Save();
                AccountStatusChanged?.Invoke(this, account);
            }
        }
    }

    public bool HasAvailableAccounts(string provider)
    {
        lock (_lock)
        {
            ClearExpiredRateLimits();
            return _accounts.Any(a => 
                a.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase) &&
                a.IsEnabled &&
                a.Status == AccountStatus.Connected &&
                (!a.RateLimitedUntil.HasValue || a.RateLimitedUntil.Value <= DateTime.UtcNow));
        }
    }

    public void IncrementRequestCount(string accountId)
    {
        lock (_lock)
        {
            var account = _accounts.FirstOrDefault(a => a.Id == accountId);
            if (account != null)
            {
                account.RequestCount++;
                account.LastUsed = DateTime.UtcNow;
                Save();
            }
        }
    }

    public void IncrementErrorCount(string accountId)
    {
        lock (_lock)
        {
            var account = _accounts.FirstOrDefault(a => a.Id == accountId);
            if (account != null)
            {
                account.ErrorCount++;
                Save();
            }
        }
    }

    public void RemoveAccount(string accountId)
    {
        lock (_lock)
        {
            _accounts.RemoveAll(a => a.Id == accountId);
            Save();
        }
    }

    public ProviderStatus GetProviderStatus(string provider)
    {
        lock (_lock)
        {
            var providerAccounts = _accounts.Where(a => a.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase)).ToList();
            return new ProviderStatus
            {
                Provider = provider,
                TotalAccounts = providerAccounts.Count,
                ActiveAccounts = providerAccounts.Count(a => a.Status == AccountStatus.Connected && a.IsEnabled),
                RateLimitedAccounts = providerAccounts.Count(a => a.Status == AccountStatus.RateLimited)
            };
        }
    }

    private void Load()
    {
        if (!File.Exists(_accountsPath))
            return;

        try
        {
            var json = File.ReadAllText(_accountsPath);
            var accounts = JsonSerializer.Deserialize<List<AccountInfo>>(json);
            if (accounts != null)
            {
                foreach (var account in accounts)
                {
                    account.Status = AccountStatus.Disconnected;
                }
                _accounts.AddRange(accounts);
            }
        }
        catch
        {
        }
    }

    private void Save()
    {
        var json = JsonSerializer.Serialize(_accounts, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_accountsPath, json);
    }
}