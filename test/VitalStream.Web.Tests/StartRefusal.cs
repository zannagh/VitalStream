// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace VitalStream.Web.Tests;

/// <summary>
/// Remembers the exception the host logged as "Hosting failed to start". When a host refuses to start, the factory
/// of the test project races: the entry point disposes the host while the factory still reads its services, so the
/// test may get an ObjectDisposedException instead of the refusal (about once in several hundred starts under load).
/// The log entry is written before any of that, so it always holds the real refusal.
/// </summary>
internal sealed class StartRefusal : ILoggerProvider
{
    private const string HostCategory = "Microsoft.Extensions.Hosting.Internal.Host";

    private Exception? logged;

    public Exception? Logged => Volatile.Read(ref logged);

    public ILogger CreateLogger(string categoryName) =>
        categoryName == HostCategory ? new Capture(this) : NullLogger.Instance;

    public void Dispose()
    {
    }

    private sealed class Capture(StartRefusal owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (exception is not null)
            {
                Interlocked.CompareExchange(ref owner.logged, exception, null);
            }
        }
    }
}
