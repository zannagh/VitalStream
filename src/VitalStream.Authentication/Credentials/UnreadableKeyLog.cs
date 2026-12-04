// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Logging;

namespace VitalStream.Authentication.Credentials;

/// <summary>
/// Tells the operator that a key was refused because its row cannot be read: its id and the type of what was thrown,
/// never the exception's text, which could quote the row.
/// </summary>
public sealed partial class UnreadableKeyLog(ILogger<UnreadableKeyLog> logger)
{
    public const string Category = "VitalStream.Authentication.Credentials.UnreadableKeyLog";

    public void Refused(Guid credentialId, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        LogRefused(credentialId, exception.GetType().FullName ?? "unknown");
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "A key was refused: its row cannot be read ({KeyId}, {ThrownType})")]
    private partial void LogRefused(Guid keyId, string thrownType);
}
