namespace AuthBridge.Core.Configuration;

public class AppSettings
{
    public int ProxyPort { get; set; } = 8000;
    public bool UseTls { get; set; } = false;
    public bool AutoStart { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public string DefaultProvider { get; set; } = "claude";
    public LoadBalanceStrategy LoadBalanceStrategy { get; set; } = LoadBalanceStrategy.RoundRobin;
    public int HealthCheckIntervalSeconds { get; set; } = 300;
    public int RequestTimeoutSeconds { get; set; } = 120;
    public int MaxRetries { get; set; } = 3;
    public LogLevel LogLevel { get; set; } = LogLevel.Info;
}

public enum LoadBalanceStrategy
{
    RoundRobin,
    LeastUsed,
    Priority,
    Random
}

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}

public class ProviderConfig
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public string BaseUrl { get; set; } = string.Empty;
    public List<string> SupportedModels { get; set; } = new();
    public Dictionary<string, string> ModelMapping { get; set; } = new();
}
