// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.AccountSetupFlows;
using static VitalStream.Web.Tests.Accounts.KeyLifecycleTests;
using static VitalStream.Web.Tests.Accounts.KeyRotationTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Runs a full rotation and a recovery, with refusals, with all log levels on. No passphrase, recovery code (old or
/// new, with or without hyphens) and no byte of the new root, identity or group keys reaches a log line, a span or a
/// response other than the one that hands a new code out.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class KeyRotationCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task RotationAndRecovery_LeaveNoSecretInLogsSpansOrRefusals()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, passphrase, code) = await SetUpAccountAsync(host);
        var refusals = new StringBuilder();
        await AccountSetupFlows.UnlockAsync(host, userId, browser, passphrase);
        refusals.Append(await (await browser.PostAsync("/account/keys/rotate", new { passphrase = Marker })).Content.ReadAsStringAsync());
        var rotated = await StartAsync(browser, "/account/keys/rotate", new { passphrase = NewPassphrase });
        refusals.Append(await (await browser.PostAsync("/account/keys/confirm", new { lastGroup = Marker })).Content.ReadAsStringAsync());
        await browser.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(rotated) });

        using var fresh = await IdentityFlows.SignedInAsync(host, userId);
        refusals.Append(await (await RecoverAsync(fresh, code, NewPassphrase)).Content.ReadAsStringAsync());
        refusals.Append(await (await RecoverAsync(fresh, Marker, NewPassphrase)).Content.ReadAsStringAsync());
        var recovered = await StartAsync(fresh, "/account/recover", new { recoveryCode = rotated, passphrase = NewPassphrase + " " + Marker });
        await fresh.PostAsync("/account/keys/confirm", new { lastGroup = LastGroup(recovered) });
        var keyBytes = Export(host, userId);
        await host.Factory.DisposeAsync();

        string[] secrets =
        [
            Marker, passphrase, NewPassphrase, code, rotated, recovered,
            code.Replace("-", string.Empty, StringComparison.Ordinal), rotated.Replace("-", string.Empty, StringComparison.Ordinal),
            .. keyBytes.SelectMany(b => new[] { Convert.ToHexString(b), Convert.ToBase64String(b) }),
        ];
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, refusals.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.Contains("/account/recover", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/keys/confirm", host.Spans.Text, StringComparison.Ordinal);
    }

    private static List<byte[]> Export(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        var session = vault.Sessions().Single(s => vault.IsUnlocked(s, userId));
        Assert.True(vault.TryUse(session, userId, keys =>
        {
            var root = new byte[RootKey.Size];
            keys.RootKey.Export(root);
            return (List<byte[]>)[root, keys.IdentityKey!.Export(KeyBlobFormat.RawPrivateKey), .. keys.AllGroupKeys.Values.Select(k => k.Export(KeyBlobFormat.RawPrivateKey))];
        }, out var bytes));
        Assert.Equal(2 + (3 * Enum.GetValues<VitalStream.Core.Entities.TypeGroup>().Length), bytes!.Count); // root, identity, and three epochs of every group
        return bytes;
    }
}
