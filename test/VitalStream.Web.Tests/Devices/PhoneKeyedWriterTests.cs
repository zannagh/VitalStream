// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Write clients of a phone-keyed account: made on the web with their own signing key, paused as new, listed for the phone
/// as writers and approved with a write grant (no wraps). Their writes are refused until the intake checks the client's
/// signature.
/// </summary>
public sealed class PhoneKeyedWriterTests
{
    [PostgresFact]
    public async Task AWriteClient_IsApprovedWithAWriteGrant_AndItsUnsignedWritesAreRefused()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using var signer = SigningKeys.FromSeed(new byte[32]);
        var signingKey = signer.PublicKey.Export(KeyBlobFormat.RawPublicKey);

        Assert.Equal(HttpStatusCode.BadRequest, (await CredentialFlows.CreateAsync(browser, Writer(["vitals"], "not a key"))).StatusCode);
        using (var restricted = await CredentialFlows.CreateAsync(browser, Writer([WriteFlows.Glucose], Convert.ToBase64String(signingKey), [WriteFlows.Glucose])))
        {
            Assert.Equal(HttpStatusCode.Conflict, restricted.StatusCode);
        }

        var (writerId, token) = await CredentialFlows.CreatedAsync(browser, Writer(["vitals"], Convert.ToBase64String(signingKey)));
        Assert.Equal(CredentialPause.New, (await CredentialFlows.RowAsync(host, moved.UserId, writerId)).PauseReason);
        using (var listed = await moved.Phone.GetAsync(GrantsPath))
        {
            var entry = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == writerId);
            Assert.Equal("writer", entry.GetProperty("kind").GetString());
            Assert.Equal(signingKey, entry.GetProperty("publicKey").GetBytesFromBase64());
        }

        var now = host.Clock.GetUtcNow();
        var readGrant = Grant(moved, writerId, now, signingKey);
        var writeGrant = Grant(moved, writerId, now, signingKey, access: "write");
        var readerWithWriteGrant = Grant(moved, moved.ReaderId, now, signingKey, access: "write");
        await ListAsync(host, moved, readGrant, writeGrant, readerWithWriteGrant);
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, readerWithWriteGrant)), "access");
        await AssertRefusedAsync(await PostAsync(moved, WriterUpload(writerId, writeGrant, Upload(moved, writerId, writeGrant))), "wraps");
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, WriterUpload(writerId, writeGrant))).StatusCode);
        Assert.Null((await CredentialFlows.RowAsync(host, moved.UserId, writerId)).PausedAt);

        var consumer = new SyntheticConsumer(host, token);
        using var write = await WriteFlows.PostAsync(consumer, WriteFlows.Request("weigh-in", WriteFlows.BodyMass, host.Clock.Now.ToUnixTimeMilliseconds() * 1000, 72.5, "kg"));
        Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
    }

    private static object Writer(string[] writes, string signingKey, string[]? consent = null) =>
        new { name = "Synthetic writer", readGroups = Array.Empty<string>(), writes, readsOwnWrites = false, consentedRestrictedTypes = consent, signingKey };

    // A write grant's upload: no wraps, or the reader-style upload's wraps to show they are refused.
    private static object WriterUpload(Guid credentialId, byte[] grant, object? withWraps = null) =>
        withWraps ?? new { credentialId, grant, wraps = Array.Empty<object>() };
}
