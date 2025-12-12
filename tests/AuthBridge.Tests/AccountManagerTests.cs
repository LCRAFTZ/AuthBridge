using AuthBridge.Core.Configuration;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using Xunit;

namespace AuthBridge.Tests;

public class AccountManagerTests : IDisposable
{
    private readonly AccountManager _manager;
    private readonly string _testPath;

    public AccountManagerTests()
    {
        _testPath = Path.Combine(Path.GetTempPath(), $"authbridge_accounts_test_{Guid.NewGuid()}.json");
        _manager = new AccountManager(_testPath);
    }

    public void Dispose()
    {
        if (File.Exists(_testPath))
            File.Delete(_testPath);
    }

    [Fact]
    public void GetNextAvailableAccount_SkipsRateLimitedAccounts()
    {
        var account1 = _manager.AddAccount("claude", "Account 1");
        var account2 = _manager.AddAccount("claude", "Account 2");
        
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account2.Id, AccountStatus.Connected);
        _manager.MarkAccountRateLimited(account1.Id);

        var selected = _manager.GetNextAvailableAccount("claude");

        Assert.NotNull(selected);
        Assert.Equal(account2.Id, selected.Id);
    }

    [Fact]
    public void GetNextAvailableAccount_SkipsExpiredAccounts()
    {
        var account1 = _manager.AddAccount("chatgpt", "Account 1");
        var account2 = _manager.AddAccount("chatgpt", "Account 2");
        
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account2.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Expired);

        var selected = _manager.GetNextAvailableAccount("chatgpt");

        Assert.NotNull(selected);
        Assert.Equal(account2.Id, selected.Id);
    }

    [Fact]
    public void GetNextAvailableAccount_NoAvailableAccounts_ReturnsNull()
    {
        var account1 = _manager.AddAccount("claude", "Account 1");
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Connected);
        _manager.MarkAccountRateLimited(account1.Id);

        var selected = _manager.GetNextAvailableAccount("claude");

        Assert.Null(selected);
    }

    [Fact]
    public void GetNextAvailableAccount_ExcludesSpecificAccounts()
    {
        var account1 = _manager.AddAccount("claude", "Account 1");
        var account2 = _manager.AddAccount("claude", "Account 2");
        var account3 = _manager.AddAccount("claude", "Account 3");
        
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account2.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account3.Id, AccountStatus.Connected);

        var exclude = new HashSet<string> { account1.Id, account2.Id };
        var selected = _manager.GetNextAvailableAccount("claude", LoadBalanceStrategy.RoundRobin, exclude);

        Assert.NotNull(selected);
        Assert.Equal(account3.Id, selected.Id);
    }

    [Fact]
    public void HasAvailableAccounts_WithConnectedAccount_ReturnsTrue()
    {
        var account = _manager.AddAccount("claude", "Test Account");
        _manager.UpdateAccountStatus(account.Id, AccountStatus.Connected);

        var hasAvailable = _manager.HasAvailableAccounts("claude");

        Assert.True(hasAvailable);
    }

    [Fact]
    public void HasAvailableAccounts_AllRateLimited_ReturnsFalse()
    {
        var account = _manager.AddAccount("claude", "Test Account");
        _manager.UpdateAccountStatus(account.Id, AccountStatus.Connected);
        _manager.MarkAccountRateLimited(account.Id);

        var hasAvailable = _manager.HasAvailableAccounts("claude");

        Assert.False(hasAvailable);
    }

    [Fact]
    public void RoundRobin_MultipleAccounts_CyclesThroughAll()
    {
        var account1 = _manager.AddAccount("claude", "Account 1");
        var account2 = _manager.AddAccount("claude", "Account 2");
        
        _manager.UpdateAccountStatus(account1.Id, AccountStatus.Connected);
        _manager.UpdateAccountStatus(account2.Id, AccountStatus.Connected);

        var selected1 = _manager.GetNextAvailableAccount("claude", LoadBalanceStrategy.RoundRobin);
        var selected2 = _manager.GetNextAvailableAccount("claude", LoadBalanceStrategy.RoundRobin);
        var selected3 = _manager.GetNextAvailableAccount("claude", LoadBalanceStrategy.RoundRobin);

        Assert.NotEqual(selected1!.Id, selected2!.Id);
        Assert.Equal(selected1.Id, selected3!.Id);
    }
}
