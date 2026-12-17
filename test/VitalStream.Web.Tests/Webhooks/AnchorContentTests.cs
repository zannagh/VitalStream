// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>An anchor file that exists without what this server writes is a lost one, not a fresh one.</summary>
[Trait("Db", "Postgres")]
public sealed class AnchorContentTests
{
    [PostgresTheory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"11111111-1111-1111-1111-111111111111\":null}")]
    public async Task ARevokedKeyPutBack_GetsNothing_AndTheFileIsLost(string content)
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await CredentialFlows.AccountAsync(host);
        var (id, secret) = await CredentialFlows.CreatedAsync(browser, CredentialFlows.Body(read: ["sleep"]));
        var copy = await RestoredRows.CopyAsync(host, userId, id);
        (await CredentialFlows.RevokeAsync(browser, id)).EnsureSuccessStatusCode();
        await copy.PutBackAsync(host);
        var anchors = host.Factory.Services.GetRequiredService<ManifestAnchors>();
        Forget(anchors);
        await File.WriteAllTextAsync(host.AnchorFile, content);

        // Refused, or the request fails: either way the key gets nothing.
        CredentialAuthOutcome? outcome = null;
        await Record.ExceptionAsync(async () => outcome = await CredentialFlows.AuthenticateAsync(host, secret));

        Assert.NotEqual(CredentialAuthOutcome.Accepted, outcome);
        Assert.True(anchors.IsLost);
        Assert.Equal(content, await File.ReadAllTextAsync(host.AnchorFile));
        Assert.True(await host.Factory.Services.GetServices<IHostedService>().OfType<AnchorFileCheck>().Single().IsMissingAsync(default));
    }

    private static void Forget(ManifestAnchors anchors) =>
        typeof(ManifestAnchors).GetField("entries", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(anchors, null);
}
