// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialRotationTests;
using static VitalStream.Web.Tests.Devices.UploadTests;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Uploads from a device a reset of a server-keyed account left waiting for confirmation: refused until it confirms
/// against the account's server-held identity key. A phone-keyed reset unpairs the phone instead. It creates a
/// server-keyed account and goes with the server-keyed core.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class ServerKeyedUploadTests
{
    [PostgresFact]
    public async Task DeviceWaitingForConfirmation_CannotUpload_UntilItConfirms()
    {
        await using var host = IdentityHost.Start();
        var (userId, _, phone) = await PairedAsync(host);
        var (batch, dataKey) = await SyntheticBatch.SealAsync(host, userId, [Guid.NewGuid()]);
        using var owned = dataKey;
        await using (var context = host.Contexts.For(userId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, true));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(phone, batch)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await phone.SendAsync(HttpMethod.Post, "/sync/v1/device/confirm")).StatusCode);
        Assert.Equal(1, (await UploadAsync(phone, batch)).GetProperty("accepted").GetInt32());
    }
}
