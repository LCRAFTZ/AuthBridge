using System.Text.Json;

namespace AuthBridge.Security;

public class TokenStorage
{
    private readonly CredentialVault _vault;
    private const string TokenPrefix = "token:";
    private const string CookiePrefix = "cookies:";

    public TokenStorage(CredentialVault vault)
    {
        _vault = vault;
    }

    public void StoreToken(string accountId, TokenData token)
    {
        var json = JsonSerializer.Serialize(token);
        _vault.StoreCredential($"{TokenPrefix}{accountId}", json);
    }

    public TokenData? GetToken(string accountId)
    {
        var json = _vault.GetCredential($"{TokenPrefix}{accountId}");
        if (string.IsNullOrEmpty(json))
            return null;

        return JsonSerializer.Deserialize<TokenData>(json);
    }

    public void StoreCookies(string accountId, Dictionary<string, string> cookies)
    {
        var json = JsonSerializer.Serialize(cookies);
        _vault.StoreCredential($"{CookiePrefix}{accountId}", json);
    }

    public Dictionary<string, string>? GetCookies(string accountId)
    {
        var json = _vault.GetCredential($"{CookiePrefix}{accountId}");
        if (string.IsNullOrEmpty(json))
            return null;

        return JsonSerializer.Deserialize<Dictionary<string, string>>(json);
    }

    public void RemoveAccount(string accountId)
    {
        _vault.RemoveCredential($"{TokenPrefix}{accountId}");
        _vault.RemoveCredential($"{CookiePrefix}{accountId}");
    }

    public IEnumerable<string> GetAllAccountIds()
    {
        return _vault.GetAllKeys()
            .Where(k => k.StartsWith(TokenPrefix))
            .Select(k => k.Substring(TokenPrefix.Length))
            .Distinct();
    }
}

public class TokenData
{
    public string AccessToken { get; set; } = string.Empty;
    public string? RefreshToken { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public string? TokenType { get; set; }
    public string? Scope { get; set; }
    public Dictionary<string, string>? AdditionalData { get; set; }
}
