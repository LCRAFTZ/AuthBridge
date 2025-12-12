using AuthBridge.Core.Configuration;
using AuthBridge.Core.Models;
using AuthBridge.Core.Services;
using AuthBridge.Gateways;
using AuthBridge.Gateways.Claude;
using AuthBridge.Gateways.ChatGpt;
using AuthBridge.Gateways.Gemini;
using AuthBridge.Gateways.Perplexity;
using AuthBridge.Proxy;
using AuthBridge.Security;
using AuthBridge.UI.WinForms.Forms;

namespace AuthBridge.UI.WinForms;

public class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly ContextMenuStrip _contextMenu;
    private readonly AppSettings _settings;
    private readonly AccountManager _accountManager;
    private readonly CredentialVault _vault;
    private readonly TokenStorage _tokenStorage;
    private readonly ProxyServer _proxyServer;
    private readonly List<IGateway> _gateways;
    private readonly FileLogger _fileLogger;
    private readonly ToolStripMenuItem _startStopItem;
    private readonly ToolStripMenuItem _statusItem;
    private System.Threading.Timer? _healthCheckTimer;
    private AccountInfo? _lastExpiredAccount;

    public TrayApplicationContext()
    {
        _settings = LoadSettings();
        _vault = new CredentialVault();
        _tokenStorage = new TokenStorage(_vault);
        _accountManager = new AccountManager();
        _fileLogger = new FileLogger();

        var httpClient = new HttpClient();
        _gateways = new List<IGateway>
        {
            new ClaudeGateway(httpClient, _tokenStorage),
            new ChatGptGateway(httpClient, _tokenStorage),
            new GeminiGateway(httpClient, _tokenStorage),
            new PerplexityGateway(httpClient, _tokenStorage)
        };

        _proxyServer = new ProxyServer(_settings, _accountManager, _gateways);
        _proxyServer.LogMessage += OnProxyLog;

        _contextMenu = new ContextMenuStrip();
        
        _statusItem = new ToolStripMenuItem("Status: Stopped") { Enabled = false };
        _startStopItem = new ToolStripMenuItem("Start Server", null, OnStartStop);
        
        _contextMenu.Items.Add(_statusItem);
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(_startStopItem);
        _contextMenu.Items.Add(new ToolStripMenuItem("Accounts...", null, OnAccounts));
        _contextMenu.Items.Add(new ToolStripMenuItem("Settings...", null, OnSettings));
        _contextMenu.Items.Add(new ToolStripMenuItem("Logs...", null, OnLogs));
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add(new ToolStripMenuItem("About...", null, OnAbout));
        _contextMenu.Items.Add(new ToolStripMenuItem("Exit", null, OnExit));

        _trayIcon = new NotifyIcon
        {
            Icon = CreateIcon(),
            Text = $"AuthBridge v0.9.0",
            ContextMenuStrip = _contextMenu,
            Visible = true
        };

        _trayIcon.DoubleClick += OnAccounts;
        _trayIcon.BalloonTipClicked += OnBalloonClicked;

        _fileLogger.LogInfo("AuthBridge started");

        if (_settings.AutoStart)
            _ = StartServerAsync();

        StartHealthCheckTimer();
    }

    private void OnProxyLog(object? sender, string message)
    {
        _fileLogger.LogInfo(message);
        System.Diagnostics.Debug.WriteLine(message);
    }

    private void StartHealthCheckTimer()
    {
        var interval = TimeSpan.FromSeconds(_settings.HealthCheckIntervalSeconds);
        _healthCheckTimer = new System.Threading.Timer(
            async _ => await RunHealthChecksAsync(),
            null,
            interval,
            interval);
    }

    private async Task RunHealthChecksAsync()
    {
        foreach (var account in _accountManager.GetAccounts())
        {
            if (account.Status != AccountStatus.Connected)
                continue;

            var gateway = _gateways.FirstOrDefault(g => 
                g.ProviderName.Equals(account.Provider, StringComparison.OrdinalIgnoreCase));
            
            if (gateway == null)
                continue;

            try
            {
                var isValid = await gateway.ValidateCredentialsAsync(account.Id);
                if (!isValid)
                {
                    _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Expired);
                    _lastExpiredAccount = account;
                    ShowExpiredSessionBalloon(account);
                }
            }
            catch
            {
                _accountManager.UpdateAccountStatus(account.Id, AccountStatus.Error);
            }
        }
    }

    private void ShowExpiredSessionBalloon(AccountInfo account)
    {
        if (_trayIcon.Visible)
        {
            _trayIcon.ShowBalloonTip(
                5000,
                "AuthBridge: Session Expired",
                $"{account.Provider} session expired. Click to reconnect.",
                ToolTipIcon.Warning);
        }
    }

    private void OnBalloonClicked(object? sender, EventArgs e)
    {
        var form = new AccountsForm(_accountManager, _tokenStorage, _gateways);
        form.Show();
        
        if (_lastExpiredAccount != null)
        {
            form.SelectAccount(_lastExpiredAccount.Id);
        }
    }

    private async void OnStartStop(object? sender, EventArgs e)
    {
        if (_proxyServer.IsRunning)
            await StopServerAsync();
        else
            await StartServerAsync();
    }

    private async Task StartServerAsync()
    {
        try
        {
            await _proxyServer.StartAsync();
            UpdateStatus(true);
            _fileLogger.LogInfo($"Server started on port {_settings.ProxyPort}");
            _trayIcon.ShowBalloonTip(2000, "AuthBridge", $"Server started on port {_settings.ProxyPort}", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            _fileLogger.LogError("Failed to start server", ex);
            MessageBox.Show($"Failed to start server: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private async Task StopServerAsync()
    {
        await _proxyServer.StopAsync();
        UpdateStatus(false);
        _fileLogger.LogInfo("Server stopped");
        _trayIcon.ShowBalloonTip(2000, "AuthBridge", "Server stopped", ToolTipIcon.Info);
    }

    private void UpdateStatus(bool running)
    {
        _statusItem.Text = running ? $"Status: Running on :{_settings.ProxyPort}" : "Status: Stopped";
        _startStopItem.Text = running ? "Stop Server" : "Start Server";
        _trayIcon.Icon = CreateIcon(running);
    }

    private void OnAccounts(object? sender, EventArgs e)
    {
        var form = new AccountsForm(_accountManager, _tokenStorage, _gateways);
        form.Show();
    }

    private void OnSettings(object? sender, EventArgs e)
    {
        var form = new SettingsForm(_settings);
        if (form.ShowDialog() == DialogResult.OK)
            SaveSettings();
    }

    private void OnLogs(object? sender, EventArgs e)
    {
        var form = new LogsForm(_proxyServer);
        form.Show();
    }

    private void OnAbout(object? sender, EventArgs e)
    {
        MessageBox.Show(
            "AuthBridge v0.9.0\n\n" +
            "A local OpenAI-compatible proxy for Claude and ChatGPT.\n\n" +
            "Logs: %LOCALAPPDATA%\\AuthBridge\\logs\\\n" +
            "Settings: %LOCALAPPDATA%\\AuthBridge\\settings.json",
            "About AuthBridge",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private async void OnExit(object? sender, EventArgs e)
    {
        _healthCheckTimer?.Dispose();
        
        if (_proxyServer.IsRunning)
            await StopServerAsync();
        
        _fileLogger.LogInfo("AuthBridge exited");
        _fileLogger.Dispose();
        
        _trayIcon.Visible = false;
        Application.Exit();
    }

    private static Icon CreateIcon(bool active = false)
    {
        var bitmap = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Transparent);
        
        using var brush = new SolidBrush(active ? Color.LimeGreen : Color.Gray);
        g.FillEllipse(brush, 2, 2, 12, 12);
        
        using var pen = new Pen(Color.White, 1);
        g.DrawEllipse(pen, 2, 2, 12, 12);
        
        return Icon.FromHandle(bitmap.GetHicon());
    }

    private AppSettings LoadSettings()
    {
        var path = GetSettingsPath();
        if (File.Exists(path))
        {
            try
            {
                var json = File.ReadAllText(path);
                return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
            catch { }
        }
        return new AppSettings();
    }

    private void SaveSettings()
    {
        var path = GetSettingsPath();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        
        var json = System.Text.Json.JsonSerializer.Serialize(_settings, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    private static string GetSettingsPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AuthBridge",
        "settings.json");
}