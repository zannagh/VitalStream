// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Warns at start, without refusing it, when the key file can be read or written by its group or by others (common
/// for mounted secrets, but then other users of the host can read the pepper), or when it lies on the data volume,
/// which is likely backed up together with the database.
/// </summary>
public sealed partial class KeyFileWarnings(
    IOptions<InstanceKeyOptions> keys,
    IOptions<SetupOptions> setup,
    ILogger<KeyFileWarnings> logger) : IHostedService
{
    private const UnixFileMode Shared =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var file = Path.GetFullPath(keys.Value.File);
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(file) & Shared) != 0)
        {
            LogShared();
        }

        var dataVolume = Path.GetDirectoryName(Path.GetFullPath(setup.Value.TokenFile));
        if (dataVolume is not null && file.StartsWith(dataVolume + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            LogOnDataVolume();
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "The instance key file can be read or written by other users; make it readable by the service user only")]
    private partial void LogShared();

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The instance key file lies on the data volume, which may be backed up with the database; keep it elsewhere")]
    private partial void LogOnDataVolume();
}
