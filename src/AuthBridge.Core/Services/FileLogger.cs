namespace AuthBridge.Core.Services;

public class FileLogger : IDisposable
{
    private readonly string _logDirectory;
    private StreamWriter? _writer;
    private string _currentLogFile = "";
    private readonly object _lock = new();

    public FileLogger()
    {
        _logDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AuthBridge",
            "logs");
        
        if (!Directory.Exists(_logDirectory))
            Directory.CreateDirectory(_logDirectory);
    }

    public void Log(string message, LogLevel level = LogLevel.Info)
    {
        var timestamp = DateTime.Now;
        var logEntry = $"[{timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
        
        lock (_lock)
        {
            EnsureLogFile(timestamp);
            _writer?.WriteLine(logEntry);
            _writer?.Flush();
        }
    }

    public void LogInfo(string message) => Log(message, LogLevel.Info);
    public void LogWarning(string message) => Log(message, LogLevel.Warning);
    public void LogError(string message) => Log(message, LogLevel.Error);
    public void LogError(string message, Exception ex) => Log($"{message}: {ex.Message}\n{ex.StackTrace}", LogLevel.Error);

    private void EnsureLogFile(DateTime timestamp)
    {
        var expectedFile = Path.Combine(_logDirectory, $"authbridge_{timestamp:yyyyMMdd}.log");
        
        if (_currentLogFile != expectedFile)
        {
            _writer?.Dispose();
            _currentLogFile = expectedFile;
            _writer = new StreamWriter(_currentLogFile, append: true) { AutoFlush = true };
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }
}

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}
