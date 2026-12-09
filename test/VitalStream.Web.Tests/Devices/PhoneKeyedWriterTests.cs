// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSec.Cryptography;
using VitalStream.Authentication.Writes;
using VitalStream.Core.Entities;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Writes;
using VitalStream.Web.Tests.Credentials;
using VitalStream.Web.Tests.Identity;
using VitalStream.Web.Tests.Writes;
using static VitalStream.Web.Tests.Devices.CredentialGrantFlows;
using static VitalStream.Web.Tests.Devices.PhoneMoveFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// Write clients of a phone-keyed account: made on the web with their own signing key, approved with a write grant (no
/// wraps), and their writes queued only when the client signed them under a write grant in force. The phone gets the
/// signature and the grant with each write.
/// </summary>
public sealed class PhoneKeyedWriterTests
{
    private const string Rate = WriteFlows.HeartRate;

    [PostgresFact]
    public async Task AWriteClient_IsApprovedWithAWriteGrant_AndOnlyItsSignedWritesAreQueued()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using var signer = SigningKeys.FromSeed(new byte[32]);
        using var stranger = SigningKeys.FromSeed(Enumerable.Repeat((byte)7, 32).ToArray());
        var signingKey = signer.PublicKey.Export(KeyBlobFormat.RawPublicKey);

        Assert.Equal(HttpStatusCode.BadRequest, (await CredentialFlows.CreateAsync(browser, Writer(["vitals"], "not a key"))).StatusCode);
        using (var restricted = await CredentialFlows.CreateAsync(browser, Writer([WriteFlows.Glucose], Convert.ToBase64String(signingKey), [WriteFlows.Glucose])))
        {
            Assert.Equal(HttpStatusCode.Conflict, restricted.StatusCode);
        }

        var (writerId, token) = await CredentialFlows.CreatedAsync(browser, Writer(["vitals"], Convert.ToBase64String(signingKey)));
        using var consumer = new SyntheticConsumer(host, token);
        Assert.Equal(CredentialPause.New, (await CredentialFlows.RowAsync(host, moved.UserId, writerId)).PauseReason);
        await AssertProblemAsync(await WriteFlows.PostAsync(consumer, Signed(host, moved.UserId, writerId, signer, "early")), "not approved");
        using (var listed = await moved.Phone.GetAsync(GrantsPath))
        {
            var entry = (await listed.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == writerId);
            Assert.Equal("writer", entry.GetProperty("kind").GetString());
            Assert.Equal(signingKey, entry.GetProperty("publicKey").GetBytesFromBase64());
        }

        var writeGrant = await ApproveAsync(host, moved, writerId, signingKey);

        await AssertProblemAsync(await WriteFlows.PostAsync(consumer, WriteFlows.Request("plain", Rate, NowUs(host), 72, "count/min")), "own signature");
        await AssertProblemAsync(await WriteFlows.PostAsync(consumer, Signed(host, moved.UserId, writerId, stranger, "stranger")), "does not verify");
        using var queued = await WriteFlows.PostAsync(consumer, Signed(host, moved.UserId, writerId, signer, "good"));
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        using (var deletion = await SignedDeleteAsync(consumer, moved.UserId, writerId, signer, host))
        {
            Assert.Equal(HttpStatusCode.NotFound, deletion.StatusCode);
        }

        using var fetched = await moved.Phone.GetAsync("/sync/v1/writes");
        var item = (await fetched.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("writes").EnumerateArray().Single();
        Assert.Equal(64, item.GetProperty("clientSignature").GetBytesFromBase64().Length);
        Assert.Equal(host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), item.GetProperty("clientSignedAtMs").GetInt64());
        Assert.Equal(writeGrant, item.GetProperty("clientGrant").GetBytesFromBase64());
    }

    [PostgresFact]
    public async Task ANonFiniteValue_IsRefusedBeforeAnySignatureIsBuilt()
    {
        await using var host = IdentityHost.Start();
        var moved = await MovedWithClientsAsync(host);
        using var browser = await IdentityFlows.SignedInAsync(host, moved.UserId);
        using var signer = SigningKeys.FromSeed(new byte[32]);
        var (writerId, _) = await CredentialFlows.CreatedAsync(browser, Writer(["vitals"], Convert.ToBase64String(signer.PublicKey.Export(KeyBlobFormat.RawPublicKey))));
        var credential = await CredentialFlows.RowAsync(host, moved.UserId, writerId);

        using var scope = host.Factory.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<WriteQueue>();
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var request = new WriteRequest("nan", Rate, NowUs(host), NowUs(host), value, "count/min");
            var result = await queue.EnqueueAsync(credential, request, CancellationToken.None, host.Clock.GetUtcNow().ToUnixTimeMilliseconds(), new byte[64]);
            Assert.Equal(WriteOutcome.Invalid, result.Outcome);
        }
    }

    private static async Task<byte[]> ApproveAsync(IdentityHost host, MovedWithClients moved, Guid writerId, byte[] signingKey)
    {
        var now = host.Clock.GetUtcNow();
        var writeGrant = Grant(moved, writerId, now, signingKey, access: "write");
        var readerWithWriteGrant = Grant(moved, moved.ReaderId, now, signingKey, access: "write");
        await ListAsync(host, moved, Grant(moved, writerId, now, signingKey), writeGrant, readerWithWriteGrant);
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, moved.ReaderId, readerWithWriteGrant)), "access");
        await AssertRefusedAsync(await PostAsync(moved, Upload(moved, writerId, writeGrant)), "wraps");
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(moved, new { credentialId = writerId, grant = writeGrant, wraps = Array.Empty<object>() })).StatusCode);
        Assert.Null((await CredentialFlows.RowAsync(host, moved.UserId, writerId)).PausedAt);
        await using var context = host.Contexts.For(moved.UserId);
        return (await context.CredentialGrants.SingleAsync(g => g.CredentialId == writerId)).Signed;
    }

    private static long NowUs(IdentityHost host) => host.Clock.GetUtcNow().ToUnixTimeMilliseconds() * 1000;

    private static object Signed(IdentityHost host, Guid userId, Guid writerId, Key signer, string key)
    {
        var (now, at) = (NowUs(host), host.Clock.GetUtcNow().ToUnixTimeMilliseconds());
        var message = ClientWriteSignature.CreateMessage(new ClientWrite(userId, writerId, key, Rate, now, now, 72, "count/min", null, at));
        return new { idempotencyKey = key, type = Rate, startUs = now, endUs = now, value = 72.0, unit = "count/min", signedAtMs = at, signature = ClientWriteSignature.Sign(signer, message) };
    }

    private static Task<HttpResponseMessage> SignedDeleteAsync(SyntheticConsumer consumer, Guid userId, Guid writerId, Key signer, IdentityHost host)
    {
        var (sample, at) = (Guid.NewGuid(), host.Clock.GetUtcNow().ToUnixTimeMilliseconds());
        var signature = ClientWriteSignature.Sign(signer, ClientWriteSignature.DeleteMessage(userId, writerId, "delete:" + sample.ToString("N"), sample, at));
        return consumer.SendAsync(HttpMethod.Delete, $"/api/v1/samples/{sample}", r =>
        {
            r.Headers.Add("VitalStream-Signed-At", at.ToString(System.Globalization.CultureInfo.InvariantCulture));
            r.Headers.Add("VitalStream-Signature", Convert.ToBase64String(signature));
        });
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, string titlePart)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Contains(titlePart, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("title").GetString(), StringComparison.Ordinal);
        }
    }

    private static object Writer(string[] writes, string signingKey, string[]? consent = null) =>
        new { name = "Synthetic writer", readGroups = Array.Empty<string>(), writes, readsOwnWrites = false, consentedRestrictedTypes = consent, signingKey };
}
