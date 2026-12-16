// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Push;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Push;

/// <summary>The APNs key comes from the environment only; hints and tokens follow the same device checks as writes.</summary>
public sealed class PushSafetyTests
{
    private const string Token = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    [Fact]
    public void ApnsSecretsGivenAsConfiguration_AreIgnored_SoTheHostDoesNotStart()
    {
        using var factory = TestHost.Create(
            "Production",
            [
                .. PushSecrets.Settings(),
                (ApnsSecrets.PrivateKeyName, PushSecrets.KeyPem),
                (ApnsSecrets.KeyIdName, PushSecrets.KeyId),
                (ApnsSecrets.TeamIdName, PushSecrets.TeamId),
                (ApnsSecrets.TopicName, PushSecrets.Topic),
            ]);

        var thrown = TestHost.RefusedStart<Microsoft.Extensions.Options.OptionsValidationException>(factory);

        Assert.Contains(ApnsSecrets.PrivateKeyName, thrown.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", thrown.ToString(), StringComparison.Ordinal);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task TokenAndHints_OnlyForPhonesThatMayGetWrites()
    {
        var fake = new FakePushSender();
        await using var host = PushHintTests.StartWith(fake);
        await using var flows = await PhoneKeyedAsync(host);
        var worker = host.Factory.Services.GetRequiredService<PushHintWorker>();
        await SetAsync(host, flows, reconfirm: true);
        using var waiting = await PutAsync(flows);
        await SetAsync(host, flows, reconfirm: false);
        using var accepted = await PutAsync(flows);

        await SetAsync(host, flows, reconfirm: false, expired: true);
        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        await SetAsync(host, flows, reconfirm: true);
        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        await SetAsync(host, flows, reconfirm: false, swapKey: true);
        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        using var swapped = await PutAsync(flows);

        Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, swapped.StatusCode); // a swapped key fails at sign-in already
        Assert.Empty(fake.Tokens);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task TokenSetInTheDatabase_IsNeverSentTo_OnlyTheOneThePhoneRegistered()
    {
        var fake = new FakePushSender();
        await using var host = PushHintTests.StartWith(fake);
        await using var flows = await PhoneKeyedAsync(host);
        var worker = host.Factory.Services.GetRequiredService<PushHintWorker>();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, new string('e', 64)));
        }

        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        (await PutAsync(flows)).EnsureSuccessStatusCode();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, new string('f', 64)));
        }

        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        Assert.Empty(fake.Tokens);
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PushToken, Token));
        }

        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        Assert.Equal([Token], fake.Tokens);
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task RealSenderThroughItsHttpClient_LeavesTheTokenOutOfLogsAndSpans()
    {
        var handler = new RecordingApnsHandler();
        await using var host = IdentityHost.Start(
            services =>
            {
                PushSecrets.Supply(services);
                services.AddHttpClient(ApnsSender.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
            },
            PushSecrets.Settings());
        await using var flows = await PhoneKeyedAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        (await PutAsync(flows)).EnsureSuccessStatusCode();

        (await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();

        Assert.True(await handler.NextAsync(Wait));
        Assert.Equal(["/3/device/" + Token], handler.Paths);
        await host.Factory.DisposeAsync();
        Assert.DoesNotContain(Token, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Token, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
    }

    private static Task<HttpResponseMessage> PutAsync(Writes.WriteFlows flows) =>
        flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token });

    private static async Task SetAsync(IdentityHost host, Writes.WriteFlows flows, bool reconfirm, bool expired = false, bool swapKey = false)
    {
        await using var context = host.Contexts.For(flows.UserId);
        var expiry = expired ? host.Clock.Now.AddMinutes(-1) : host.Clock.Now.AddDays(30);
        await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.NeedsReconfirm, reconfirm).SetProperty(d => d.ExpiresAt, expiry));
        if (swapKey)
        {
            var key = new byte[32];
            key[0] = 9;
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.PublicKey, key));
        }
    }
}
