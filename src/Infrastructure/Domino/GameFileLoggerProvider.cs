using Microsoft.Extensions.Logging;

namespace Infrastructure.Domino;

/// <summary>Copies game events (turns and results) to the game log file; never the statistics file.</summary>
public sealed class GameFileLoggerProvider(string outputPath = "games.log") : ILoggerProvider
{
    private readonly object synchronization = new();
    private bool gameStarted;

    /// <summary>Truncates the game log at the start of a batch.</summary>
    public void BeginBatch()
    {
        lock (synchronization)
        {
            File.WriteAllText(outputPath, string.Empty);
            gameStarted = true;
        }
    }

    /// <summary>Starts writing game events; earlier games of the batch are kept.</summary>
    public void BeginGame()
    {
        lock (synchronization)
        {
            gameStarted = true;
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        new GameFileLogger(this, categoryName == typeof(LoggingGameEventSink).FullName);

    public void Dispose()
    {
    }

    private void WriteMessage(string message)
    {
        lock (synchronization)
        {
            if (gameStarted)
            {
                File.AppendAllText(outputPath, message + Environment.NewLine);
            }
        }
    }

    private sealed class GameFileLogger(GameFileLoggerProvider provider, bool isGameCategory) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => isGameCategory && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel) && eventId.Id is 1001 or 1002)
            {
                provider.WriteMessage(formatter(state, exception));
            }
        }
    }
}