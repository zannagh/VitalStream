// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Devices;

/// <summary>Which of an account's phones holds a secret, for the enrolments that recognise a retry by it.</summary>
internal static class DeviceSecrets
{
    /// <summary>
    /// The account's active phone whose stored secret is this one, if any. The stored value is bound to its device id,
    /// so each of the account's few phones is checked.
    /// </summary>
    public static async Task<Device?> HoldingSecretAsync(
        VitalStreamDbContext context,
        DeviceTokenKeys tokens,
        byte[] secretHash,
        CancellationToken cancellationToken)
    {
        var devices = await context.Devices.AsNoTracking().Where(d => d.RevokedAt == null).ToListAsync(cancellationToken);
        return devices.FirstOrDefault(d => DeviceCredential.Matches(tokens.Stored(d.Id, d.UserId, secretHash), d.TokenHash));
    }
}
