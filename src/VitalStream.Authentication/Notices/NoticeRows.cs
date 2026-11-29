// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Notices;

/// <summary>Notice rows, added by the transaction that makes the change they report, so a notice exists exactly when the change does.</summary>
public static class NoticeRows
{
    public static Notice New(Guid userId, NoticeKind kind, DateTimeOffset now, TypeGroup? group = null, Guid? deviceId = null, Guid? credentialId = null) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Kind = kind,
        Group = group,
        DeviceId = deviceId,
        CredentialId = credentialId,
        CreatedAt = now,
    };
}
