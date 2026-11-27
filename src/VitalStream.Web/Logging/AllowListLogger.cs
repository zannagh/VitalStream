// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Logging;

/// <summary>Logger for one category; see <see cref="LogLineFormatter"/> for what a line may contain.</summary>
public sealed class AllowListLogger(string category, Action<string> writeLine) : ILogger
{
    // Scopes are discarded: the framework's own scopes hold the raw request path.
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            writeLine(LogLineFormatter.Format(logLevel, category, eventId, state, exception));
        }
    }
}
