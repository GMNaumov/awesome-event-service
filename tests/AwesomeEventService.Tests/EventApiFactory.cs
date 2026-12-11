using System.Collections.Concurrent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace AwesomeEventService.Tests;

internal sealed class EventApiFactory : WebApplicationFactory<Program>
{
    public TestLogProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureLogging(logging => logging.ClearProviders().AddProvider(Logs));
    }
}

internal sealed record LogEntry(LogLevel Level, Exception? Exception, Dictionary<string, object?> Properties);

internal sealed class TestLogProvider : ILoggerProvider
{
    public ConcurrentQueue<LogEntry> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new TestLogger(this, categoryName);

    public void Dispose() { }

    private sealed class TestLogger(TestLogProvider provider, string categoryName) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (categoryName == "EventApi.Http.GlobalExceptionMiddleware" &&
                state is IEnumerable<KeyValuePair<string, object?>> properties)
            {
                provider.Entries.Enqueue(new LogEntry(logLevel, exception, properties.ToDictionary()));
            }
        }
    }
}
