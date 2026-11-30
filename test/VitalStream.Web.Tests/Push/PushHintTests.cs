// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Authentication.Push;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Writes.WriteFlows;

namespace VitalStream.Web.Tests.Push;

/// <summary>The optional silent hint: off by default, at most one per phone every 20 minutes, and a gone token is forgotten.</summary>
[Trait("Db", "Postgres")]
public sealed class PushHintTests
{
    private const string Token = "aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899";

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(1);

    [PostgresFact]
    public async Task WithoutApns_TheTokenPathsDoNotExist_AndNothingIsSent()
    {
        var fake = new FakePushSender();
        await using var host = IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton<IPushHintSender>(fake)));
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;

        using var put = await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token });
        using var queued = await PostAsync(consumer, Request("k", BodyMass, flows.NowUs, 70, "kg"));

        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        Assert.False(await fake.NextAsync(Quiet));
    }

    [PostgresFact]
    public async Task QueuedWrite_HintsItsPhone_AtMostOnceEvery20Minutes()
    {
        var fake = new FakePushSender();
        await using var host = IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton<IPushHintSender>(fake)), PushSecrets.Settings());
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using (var put = await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token.ToUpperInvariant() }))
        {
            Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
        }

        (await PostAsync(consumer, Request("1", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        Assert.True(await fake.NextAsync(Wait));
        (await PostAsync(consumer, Request("2", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        Assert.False(await fake.NextAsync(Quiet));
        host.Clock.Now += PushHints.MinInterval;
        (await PostAsync(consumer, Request("3", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        Assert.True(await fake.NextAsync(Wait));

        Assert.Equal([Token, Token], fake.Tokens);
        Assert.DoesNotContain(Token, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Token, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task GoneToken_IsForgotten_AndMalformedTokensAreRefused()
    {
        var fake = new FakePushSender { Answer = PushResult.TokenGone };
        await using var host = IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton<IPushHintSender>(fake)), PushSecrets.Settings());
        await using var flows = await StartAsync(host);
        var (_, consumer) = await flows.ConsumerAsync(["body"]);
        using var owned = consumer;
        using var bad = await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = "not-hex" });
        using var shortToken = await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = "abcd" });
        (await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token })).EnsureSuccessStatusCode();

        (await PostAsync(consumer, Request("1", BodyMass, flows.NowUs, 70, "kg"))).EnsureSuccessStatusCode();
        Assert.True(await fake.NextAsync(Wait));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, shortToken.StatusCode);
        await using var context = host.Contexts.For(flows.UserId);
        string? stored = Token;
        for (var i = 0; i < 50 && stored is not null; i++)
        {
            await Task.Delay(100);
            stored = await context.Devices.Where(d => d.Id == flows.Phone.DeviceId).Select(d => d.PushToken).SingleAsync();
        }

        Assert.Null(stored);
    }

    [PostgresFact]
    public async Task PhoneMayForgetItsToken_AndUnpairedPhonesGetNoHint()
    {
        var fake = new FakePushSender();
        await using var host = IdentityHost.Start(services => services.Replace(ServiceDescriptor.Singleton<IPushHintSender>(fake)), PushSecrets.Settings());
        await using var flows = await StartAsync(host);
        (await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token })).EnsureSuccessStatusCode();

        using var cleared = await flows.Phone.SendAsync(HttpMethod.Delete, "/sync/v1/device/push-token");
        var worker = host.Factory.Services.GetRequiredService<PushHintWorker>();
        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);
        (await flows.Phone.SendAsync(HttpMethod.Put, "/sync/v1/device/push-token", body: new { token = Token })).EnsureSuccessStatusCode();
        await using (var context = host.Contexts.For(flows.UserId))
        {
            await context.Devices.ExecuteUpdateAsync(u => u.SetProperty(d => d.RevokedAt, host.Clock.Now));
        }

        await worker.SendOneAsync(flows.UserId, flows.Phone.DeviceId, CancellationToken.None);

        Assert.Equal(HttpStatusCode.NoContent, cleared.StatusCode);
        Assert.Empty(fake.Tokens);
    }
}
