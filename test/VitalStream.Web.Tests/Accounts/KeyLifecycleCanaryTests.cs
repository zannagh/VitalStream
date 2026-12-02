// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.UnlockTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Runs passphrase changes (refused and done), an offer and a group rotation with all log levels on. No passphrase,
/// offer token, and no byte of the root, identity or group keys (the new group key included) reaches a log line, a
/// span or a response.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyLifecycleCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task KeyChanges_LeaveNoPassphraseOrKeyInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var userId = await IdentityFlows.SeedAccountAsync(host.Contexts);
        await SyntheticKeys.SeedAsync(host.Contexts, userId, Passphrase, KdfParameters.Floor, instance.QueueSigningPublicKey);
        using var browser = await IdentityFlows.SignedInAsync(host, userId);
        var responses = new StringBuilder();
        await UnlockAsync(browser, Passphrase);
        var offerText = await (await browser.GetAsync("/account/passphrase/offer")).Content.ReadAsStringAsync();
        var offer = JsonSerializer.Deserialize<JsonElement>(offerText);
        foreach (var passphrase in new[] { Marker, Marker + " Lantern 9 orbit ##q", NewPassphrase })
        {
            responses.Append(await (await ChangeAsync(browser, passphrase)).Content.ReadAsStringAsync());
        }

        responses.Append(await (await browser.PostAsync("/account/groups/vitals/rotate")).Content.ReadAsStringAsync());
        responses.Append(await (await browser.GetAsync("/account/notices")).Content.ReadAsStringAsync());
        var keyBytes = Export(host, userId);
        await host.Factory.DisposeAsync();

        string[] secrets =
        [
            Marker, "Lantern-orbit", "kettle ##swerve", offer.GetProperty("offeredPassphrase").GetString()!,
            offer.GetProperty("offerToken").GetString()!,
            .. keyBytes.SelectMany(b => new[] { Convert.ToHexString(b), Convert.ToBase64String(b) }),
        ];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("/account/passphrase", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/groups/{group}/rotate", host.Spans.Text, StringComparison.Ordinal);
    }

    private static List<byte[]> Export(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.True(vault.TryUse(vault.Sessions().Single(), userId, keys =>
        {
            var root = new byte[RootKey.Size];
            keys.RootKey.Export(root);
            return (List<byte[]>)[root, keys.IdentityKey!.Export(KeyBlobFormat.RawPrivateKey), .. keys.AllGroupKeys.Values.Select(k => k.Export(KeyBlobFormat.RawPrivateKey))];
        }, out var bytes));
        Assert.Equal(3 + Enum.GetValues<VitalStream.Core.Entities.TypeGroup>().Length, bytes!.Count); // root, identity, every group and the rotated vitals key
        return bytes;
    }
}
