using Microsoft.Extensions.Logging;

namespace SpoolCleaner.Infrastructure;

/// <summary>Minimal, thread-safe, size-limited rolling file logger.</summary>
internal sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly int _retainDays;
    private readonly object _sync = new();
    private readonly long _maxBytes = 10 * 1024 * 1024;

    public FileLoggerProvider(string directory, int retainDays)
    {
        _directory = directory;
        _retainDays = retainDays;
        try
        {
            Directory.CreateDirectory(_directory);
        }
        catch
        {
            // Logging must never take the service down.
        }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    internal void Write(string line)
    {
        try
        {
            lock (_sync)
            {
                Directory.CreateDirectory(_directory);
                var file = Path.Combine(_directory, $"spool-cleaner-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(file, line + Environment.NewLine);
                RollIfNeeded(file);
                CleanupOldFiles();
            }
        }
        catch
        {
            // ignored on purpose
        }
    }

    private void RollIfNeeded(string file)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length < _maxBytes)
        {
            return;
        }

        var rolled = Path.Combine(_directory, $"spool-cleaner-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        info.MoveTo(rolled, overwrite: true);
    }

    private void CleanupOldFiles()
    {
        if (_retainDays <= 0)
        {
            return;
        }

        var threshold = DateTime.Now.AddDays(-_retainDays);
        foreach (var old in Directory.EnumerateFiles(_directory, "spool-cleaner-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(old) < threshold)
                {
                    File.Delete(old);
                }
            }
            catch
            {
                // ignored on purpose
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            var subject = category.Contains('.') ? category[(category.LastIndexOf('.') + 1)..] : category;
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel,-11}] {subject}: {message}";
            if (exception is not null)
            {
                line += Environment.NewLine + exception;
            }

            provider.Write(line);
        }
    }
}
