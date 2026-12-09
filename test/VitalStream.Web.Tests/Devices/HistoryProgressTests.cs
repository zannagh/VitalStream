// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Uploads;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The re-sync's progress (S4): the owner's page counts a group's records under the phone's keys and those still from
/// before, and the batch that seals a group's last record from before again leaves one notice.
/// </summary>
public sealed class HistoryProgressTests
{
    [PostgresFact]
    public async Task TheLastOldRecordSealedAgain_LeavesOneNotice_AndTheCountsFollow()
    {
        await using var host = IdentityHost.Start();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var moved = await MovedWithClientsAsync(host, async (userId, phone, _) =>
        {
            var (old, oldKey) = await SyntheticBatch.SealAsync(host, userId, [first, second]);
            using (oldKey)
            {
                await UploadTests.UploadAsync(phone, old);
            }
        });
        var (keyEpoch, activity) = (moved.Change2.Manifest.KeyEpoch, moved.Change2.Manifest.Groups.Single(g => g.Group == "activity"));
        Assert.Equal(new HistoryProgress("activity", 0, 2), await ActivityAsync(host, moved));

        // Each sample at its own index, as the phone reads it again: first alone, then both (first is no longer old).
        foreach (var (uuids, count) in new[] { (new[] { first }, 0), (new[] { first, second }, 1) })
        {
            var (again, key) = SyntheticBatch.SealTo(moved.UserId, (int)keyEpoch, "activity", (int)activity.GroupEpoch, activity.PublicKey, uuids);
            using (key)
            {
                await UploadTests.UploadAsync(moved.Phone, again);
            }

            await using var context = host.Contexts.For(moved.UserId);
            Assert.Equal(count, await context.Notices.CountAsync(n => n.Kind == NoticeKind.HistoryResealed));
        }

        Assert.Equal(new HistoryProgress("activity", 2, 0), await ActivityAsync(host, moved));
    }

    private static async Task<HistoryProgress> ActivityAsync(IdentityHost host, MovedWithClients moved)
    {
        using var scope = host.Factory.Services.CreateScope();
        var progress = await scope.ServiceProvider.GetRequiredService<PhoneHistory>().ProgressAsync(moved.UserId, CancellationToken.None);
        return progress.Single(p => p.Group == "activity");
    }
}
