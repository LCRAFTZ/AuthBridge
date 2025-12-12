using AuthBridge.Security;
using Xunit;

namespace AuthBridge.Tests;

public class CredentialVaultTests : IDisposable
{
    private readonly CredentialVault _vault;
    private readonly string _testPath;

    public CredentialVaultTests()
    {
        _testPath = Path.Combine(Path.GetTempPath(), $"authbridge_test_{Guid.NewGuid()}.dat");
        _vault = new CredentialVault(_testPath);
    }

    public void Dispose()
    {
        if (File.Exists(_testPath))
            File.Delete(_testPath);
    }

    [Fact]
    public void StoreAndRetrieve_RoundTrip_ReturnsOriginalValue()
    {
        var key = "test-account-1";
        var originalSecret = "super-secret-token-12345";

        _vault.StoreCredential(key, originalSecret);
        var retrieved = _vault.GetCredential(key);

        Assert.Equal(originalSecret, retrieved);
    }

    [Fact]
    public void GetCredential_NonExistentKey_ReturnsNull()
    {
        var result = _vault.GetCredential("nonexistent-key");
        
        Assert.Null(result);
    }

    [Fact]
    public void StoreCredential_UpdateExisting_ReturnsNewValue()
    {
        var key = "test-account-2";
        var originalSecret = "original-secret";
        var updatedSecret = "updated-secret";

        _vault.StoreCredential(key, originalSecret);
        _vault.StoreCredential(key, updatedSecret);
        var retrieved = _vault.GetCredential(key);

        Assert.Equal(updatedSecret, retrieved);
    }

    [Fact]
    public void RemoveCredential_ExistingKey_RemovesSuccessfully()
    {
        var key = "test-account-3";
        _vault.StoreCredential(key, "some-secret");

        _vault.RemoveCredential(key);
        var retrieved = _vault.GetCredential(key);

        Assert.Null(retrieved);
    }

    [Fact]
    public void StoreAndRetrieve_SpecialCharacters_RoundTripSucceeds()
    {
        var key = "special-key";
        var secretWithSpecialChars = "test!@#$%^&*()_+{}|:\"<>?`~[]\\;',./\n\ttab";

        _vault.StoreCredential(key, secretWithSpecialChars);
        var retrieved = _vault.GetCredential(key);

        Assert.Equal(secretWithSpecialChars, retrieved);
    }
}
