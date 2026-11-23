using Microsoft.Extensions.Logging;

namespace OutWit.Shared.Intelligence.Provider.Anthropic.Tests.Fixtures
{
    /// <summary>
    /// Keeps every formatted log line, for tests that look for what must never be logged.
    /// </summary>
    internal sealed class LoggerFixture : ILogger
    {
        #region ILogger

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add(formatter(state, exception) + (exception?.ToString() ?? string.Empty));
        }

        #endregion

        #region Properties

        public List<string> Entries { get; } = [];

        #endregion
    }
}
