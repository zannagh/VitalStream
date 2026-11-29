// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Tests;
using VitalStream.Crypto.Wraps;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Credentials.CredentialFlows;

namespace VitalStream.Web.Tests.Credentials;

/// <summary>
/// Makes credentials, uses them right and wrong, rotates their group and revokes them, with all log levels on. No
/// credential secret, access key or verifier (as base64url, base64 or hex) reaches a log line or a span, and the secret
/// reaches no response except the one that creates it.
/// </summary>
[Trait("Db", "Postgres")]
public sealed class CredentialCanaryTests
{
    [PostgresFact]
    public async Task Credentials_LeaveNoSecretOrKeyInLogsSpansOrOtherResponses()
    {
        await using var host = IdentityHost.Start();
        var (userId, browser, _) = await UnlockedAccountAsync(host);
        var (id, credential) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var (leakedId, leaked) = await CreatedAsync(browser, Body(read: ["vitals"]));
        var markers = await MarkersAsync(host, userId, id, credential);
        markers.AddRange(await MarkersAsync(host, userId, leakedId, leaked));
        var wrong = RandomNumberGenerator.GetBytes(32);
        markers.Add(wrong);

        var responses = new StringBuilder();
        using var consumer = new SyntheticConsumer(host, credential);
        responses.Append(await (await consumer.MeAsync()).Content.ReadAsStringAsync());
        consumer.Credential = ApiCredentialToken.Format(id, wrong);
        responses.Append(await (await consumer.MeAsync()).Content.ReadAsStringAsync());
        responses.Append(await (await browser.PostAsync("/account/groups/vitals/rotate")).Content.ReadAsStringAsync());
        responses.Append(await (await RevokeAsync(browser, leakedId, "leaked")).Content.ReadAsStringAsync());
        consumer.Credential = leaked;
        responses.Append(await (await consumer.MeAsync()).Content.ReadAsStringAsync());
        responses.Append(await (await browser.GetAsync("/account/credentials")).Content.ReadAsStringAsync());
        responses.Append(await (await browser.GetAsync("/account/notices")).Content.ReadAsStringAsync());
        await host.Factory.DisposeAsync();

        foreach (var text in markers.SelectMany(m => new[] { Base64Url.EncodeToString(m), Convert.ToBase64String(m), Convert.ToHexString(m) }))
        {
            Assert.DoesNotContain(text, host.Logs.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(text, host.Spans.Text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(text, responses.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(credential, host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/api/v1/me", host.Logs.Text, StringComparison.Ordinal);
        Assert.Contains("/account/credentials", host.Spans.Text, StringComparison.Ordinal);
    }

    // The secret, its verifier and the access key it opens.
    private static async Task<List<byte[]>> MarkersAsync(IdentityHost host, Guid userId, Guid id, string credential)
    {
        var secret = Secret(credential);
        var row = await RowAsync(host, userId, id);
        using var access = CredentialAccessKey.OpenWithSecret(new WrapHeader(userId, id, row.KeyEpoch), secret, new WrappedKey(null, row.AccessWrapNonce!, row.AccessWrapCiphertext!));
        return [secret, row.Verifier, access.Bytes.ToArray()];
    }
}
