// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Webhooks;
using static VitalStream.Web.Tests.Api.ApiReadFlows;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// API reads across a phone key change: a grant is for one key epoch, so a reader granted again after a rotation is given
/// the new group keys only. What was sealed before stays listed without its payload until the phone seals it again in place.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class PhoneKeyChangeReadTests
{
    [PostgresFact]
    public async Task SamplesSealedBeforeAPhoneRotation_DoNotOpenForTheReaderGrantedAgain_UntilThePhoneSealsThemAgain()
    {
        await using var host = IdentityHost.Start();
        var account = await AccountAsync(host);
        using var owned = account.Phone;
        var (id, consumer) = await ConsumerAsync(host, account, "activity");
        using var reads = consumer;
        var before = await UploadAsync(host, account.UserId, account.Phone, 1, marker: "before");
        Assert.Equal(["before0"], WebhookDeliveryTests.Open(await OkAsync(consumer, SamplesPath())));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await account.RotateAsync(host);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(consumer, SamplesPath()));
        var after = await UploadAsync(host, account.UserId, account.Phone, 1, marker: "after");
        await account.GrantAsync(host, id, ["activity"]);

        var page = await OkAsync(consumer, SamplesPath());
        Assert.Equal(before.Concat(after).Order(), Uuids(page.GetProperty("records")).Order());
        Assert.Equal(["after0"], WebhookDeliveryTests.Open(page));

        var (again, dataKey) = await SyntheticBatch.SealAsync(host, account.UserId, before, "before");
        using (dataKey)
        {
            await UploadTests.UploadAsync(account.Phone, again);
        }

        Assert.Equal(["after0", "before0"], WebhookDeliveryTests.Open(await OkAsync(consumer, SamplesPath())).Order(StringComparer.Ordinal));
    }
}
