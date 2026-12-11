// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Webhooks;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Api;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>
/// The webhook gate on an account made by phone setup, which never had a server manifest: the anchor vouches for its key
/// epoch through its phone chain, and a hook stops once the anchor no longer holds that chain.
/// </summary>
public sealed class PhoneSetupWebhookGateTests
{
    [PostgresFact]
    public async Task AHookOfAPhoneSetupAccount_Delivers()
    {
        var sender = new RecordingSender();
        await using var host = IdentityHost.Start(
            services => services.Replace(ServiceDescriptor.Singleton<IWebhookSender>(sender)),
            ("VitalStream:Webhooks:Deliver", "false"));
        var account = await MovedWithClientsAsync(host);
        var grant = Grant(account, account.HookCredentialId, host.Clock.GetUtcNow());
        await ListAsync(host, account, grant);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(account, Upload(account, account.HookCredentialId, grant))).StatusCode);
        var (batch, dataKey) = SealedToManifest(account, [Guid.NewGuid()], "vitals", ApiReadFlows.HeartType);
        using (dataKey)
        {
            await UploadTests.UploadAsync(account.Phone, batch);
        }

        Assert.True(await WebhookFlows.MayDeliverAsync(host, account.UserId, account.HookId));
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<WebhookDispatcher>().RunAsync(account.UserId, account.HookId, CancellationToken.None));
        }

        Assert.NotEmpty(sender.Messages);
    }

    [PostgresFact]
    public async Task AHookOfAPhoneSetupAccount_Stops_WhenTheAnchorNoLongerHoldsItsPhoneChain()
    {
        await using var host = IdentityHost.Start(("VitalStream:Webhooks:Deliver", "false"));
        var account = await MovedWithClientsAsync(host);
        Assert.True(await WebhookFlows.MayDeliverAsync(host, account.UserId, account.HookId));

        // A reset the anchor carried out forgot the chain; the database still holds the account's rows (put back, say).
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        var now = host.Clock.GetUtcNow();
        anchors.IntendResetRequest(account.UserId, now);
        anchors.ConfirmResetRequest(account.UserId, now);
        anchors.BeginReset(account.UserId);
        anchors.FinishReset(account.UserId, now);

        Assert.False(await WebhookFlows.MayDeliverAsync(host, account.UserId, account.HookId));
    }
}
