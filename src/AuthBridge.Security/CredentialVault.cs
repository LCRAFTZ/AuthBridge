using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AuthBridge.Security;

public class CredentialVault
{
    private readonly string _vaultPath;
    private readonly Dictionary<string, EncryptedCredential> _credentials = new();
    private static readonly byte[] AdditionalEntropy = Encoding.UTF8.GetBytes("AuthBridge.Vault.2024");

    public CredentialVault(string? customPath = null)
    {
        _vaultPath = customPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AuthBridge",
            "vault.dat");
        
        var dir = Path.GetDirectoryName(_vaultPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        Load();
    }

    public void StoreCredential(string key, string value)
    {
        var encrypted = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value),
            AdditionalEntropy,
            DataProtectionScope.CurrentUser);

        _credentials[key] = new EncryptedCredential
        {
            Key = key,
            EncryptedValue = Convert.ToBase64String(encrypted),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        Save();
    }

    public string? GetCredential(string key)
    {
        if (!_credentials.TryGetValue(key, out var credential))
            return null;

        try
        {
            var encrypted = Convert.FromBase64String(credential.EncryptedValue);
            var decrypted = ProtectedData.Unprotect(encrypted, AdditionalEntropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public bool HasCredential(string key) => _credentials.ContainsKey(key);

    public void RemoveCredential(string key)
    {
        if (_credentials.Remove(key))
            Save();
    }

    public IEnumerable<string> GetAllKeys() => _credentials.Keys;

    private void Load()
    {
        if (!File.Exists(_vaultPath))
            return;

        try
        {
            var json = File.ReadAllText(_vaultPath);
            var data = JsonSerializer.Deserialize<VaultData>(json);
            if (data?.Credentials != null)
            {
                foreach (var cred in data.Credentials)
                    _credentials[cred.Key] = cred;
            }
        }
        catch (Exception)
        {
            // Vault corrupted, start fresh
        }
    }

    private void Save()
    {
        var data = new VaultData { Credentials = _credentials.Values.ToList() };
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(_vaultPath, json);
    }

    private class VaultData
    {
        public List<EncryptedCredential> Credentials { get; set; } = new();
    }

    private class EncryptedCredential
    {
        public string Key { get; set; } = string.Empty;
        public string EncryptedValue { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
