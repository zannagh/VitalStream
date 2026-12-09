// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Uploads to an account whose phone holds the keys: taken from the pinned phone at the epochs of the newest phone
/// manifest the anchor vouches for, and refused under the server's old epochs, for a group or epoch the manifest does not
/// list, and when the stored manifest is not the one the anchor vouches for.
/// </summary>
public sealed class PhoneKeyedUploadTests
{
    [PostgresFact]
    public async Task ABatchAtThePhoneManifestsEpochs_IsStored_AndAnythingElseIsRefused()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        var manifest = moved.Change2.Manifest;
        var activity = manifest.Groups.Single(g => g.Group == "activity");
        var (keyEpoch, groupEpoch) = ((int)manifest.KeyEpoch, (int)activity.GroupEpoch);

        var (good, goodKey) = SyntheticBatch.SealTo(moved.UserId, keyEpoch, "activity", groupEpoch, activity.PublicKey, [Guid.NewGuid(), Guid.NewGuid()]);
        using (goodKey)
        {
            using var response = await UploadTests.PostAsync(moved.Phone, good);

            // On a failure the server's own last lines say why; the status alone does not.
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {string.Join('\n', host.Logs.Text.Split('\n').TakeLast(40))}");
            var stored = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(2, stored.GetProperty("accepted").GetInt32());
        }

        // The group key row the data key names mirrors the manifest's public key, with no private half.
        await using (var context = host.Contexts.For(moved.UserId))
        {
            var row = await context.GroupKeys.SingleAsync(g => g.GroupEpoch == groupEpoch && g.Group == Core.Entities.TypeGroup.Activity);
            Assert.Equal(activity.PublicKey, row.PublicKey);
            Assert.Empty(row.WrappedPrivateKey);
        }

        await AssertRefusedAsync(moved, keyEpoch - 1, "activity", groupEpoch, activity.PublicKey, HttpStatusCode.Conflict);
        await AssertRefusedAsync(moved, keyEpoch, "activity", groupEpoch + 1, activity.PublicKey, HttpStatusCode.Conflict);

        // A database writer puts a row in front of the vouched head: the anchor no longer vouches for what is stored.
        await using (var context = host.Contexts.For(moved.UserId))
        {
            await context.PhoneManifests.ExecuteUpdateAsync(u => u.SetProperty(r => r.Hash, r => new byte[32]));
        }

        await AssertRefusedAsync(moved, keyEpoch, "activity", groupEpoch, activity.PublicKey, HttpStatusCode.ServiceUnavailable);
    }

    private static async Task AssertRefusedAsync(MovedWithClients moved, int keyEpoch, string group, int groupEpoch, byte[] key, HttpStatusCode expected)
    {
        var (batch, dataKey) = SyntheticBatch.SealTo(moved.UserId, keyEpoch, group, groupEpoch, key, [Guid.NewGuid()]);
        using (dataKey)
        {
            using var response = await UploadTests.PostAsync(moved.Phone, batch);
            Assert.Equal(expected, response.StatusCode);
        }
    }
}
