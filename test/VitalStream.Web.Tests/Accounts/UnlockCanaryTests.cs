// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Accounts.UnlockTests;

namespace VitalStream.Web.Tests.Accounts;

/// <summary>
/// Runs unlock with all log levels on: right, wrong, with keys that fail their check, and with a wrap whose KDF field is
/// out of range. No passphrase and no byte of the root, identity or group keys (hex or base64) reaches a log line, a
/// span or a response.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class UnlockCanaryTests
{
    private const string Marker = "vscanary7q9xz";

    [PostgresFact]
    public async Task Unlock_LeavesNoPassphraseOrKeyInLogsSpansOrResponses()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser) = await AccountWithKeysAsync(host);
        var responses = new StringBuilder();
        foreach (var passphrase in new[] { Marker, "vq8 Lantern-orbit 3 fizzled ##mauve", Marker + "\n" })
        {
            responses.Append(await (await UnlockAsync(browser, passphrase)).Content.ReadAsStringAsync());
            responses.Append(await (await browser.GetAsync("/account/unlock")).Content.ReadAsStringAsync());
        }

        var keyBytes = KeyBytes(host, userId);
        await TamperAndUnlockAsync(host, userId, browser, responses);
        await browser.PostAsync("/account/lock");
        await host.Factory.DisposeAsync();

        var secrets = keyBytes.SelectMany(b => new[] { Convert.ToHexString(b), Convert.ToBase64String(b) }).Concat([Marker, "Lantern-orbit"]);
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(secret, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // Positive controls: the flows were logged and traced at all, the mismatch path included.
        Assert.Contains("/account/unlock", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("do not match their public keys", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/lock", host.Spans.Text, StringComparison.Ordinal);
    }

    private static List<byte[]> KeyBytes(IdentityHost host, Guid userId)
    {
        var vault = host.Factory.Services.GetRequiredService<KeyVault>();
        Assert.True(vault.TryUse(vault.Sessions().Single(), userId, Export, out var bytes));
        return bytes!;
    }

    private static List<byte[]> Export(UnlockedKeys keys)
    {
        var root = new byte[RootKey.Size];
        keys.RootKey.Export(root);
        return [root, keys.IdentityKey!.Export(KeyBlobFormat.RawPrivateKey), .. keys.Groups.Values.Select(g => g.Key.Export(KeyBlobFormat.RawPrivateKey))];
    }

    // The exception paths: a swapped group public key, then a KDF field out of range.
    private static async Task TamperAndUnlockAsync(IdentityHost host, Guid userId, Browser browser, StringBuilder responses)
    {
        await browser.PostAsync("/account/lock");
        await using var context = host.Contexts.For(userId);
        var group = await context.GroupKeys.FirstAsync();
        var original = group.PublicKey;
        group.PublicKey = SyntheticKeys.Create(userId).Groups[0].PublicKey;
        await context.SaveChangesAsync();
        responses.Append(await (await UnlockAsync(browser, "vq8 Lantern-orbit 3 fizzled ##mauve")).Content.ReadAsStringAsync());

        group.PublicKey = original;
        var wrap = await context.KeyWraps.SingleAsync(w => w.Kind == KeyWrapKind.Passphrase);
        wrap.Kdf = """{"alg":"argon2id","m_kib":1024,"t":1,"p":1}""";
        await context.SaveChangesAsync();
        responses.Append(await (await UnlockAsync(browser, "vq8 Lantern-orbit 3 fizzled ##mauve")).Content.ReadAsStringAsync());
    }
}
