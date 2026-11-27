// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Logging;

/// <summary>
/// The only log provider of the host. It is our own provider rather than a console formatter so that no
/// configuration setting can switch to one that writes full messages.
/// </summary>
public sealed class AllowListLoggerProvider(LogOutput output) : ILoggerProvider
{
    private readonly Lock gate = new();

    public ILogger CreateLogger(string categoryName) => new AllowListLogger(categoryName, WriteLine);

    public void Dispose()
    {
        // The writer belongs to whoever created it; standard output must stay open.
    }

    private void WriteLine(string line)
    {
        lock (gate)
        {
            output.Writer.WriteLine(line);
        }
    }
}
