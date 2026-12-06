// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Immutable;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using NSec.Cryptography;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Devices;

/// <summary>What a browser and its phone do to make a browser reader, with made-up keys and wraps.</summary>
internal static class BrowserReaderFlows
{
    public const string Requests = "/account/browser-readers/requests";

    public const string Readers = "/account/browser-readers";

    public const string PhoneGrants = "/sync/v1/browser-grants";

    public static Task<HttpResponseMessage> AskAsync(Browser browser, byte[] publicKey, byte[] secret, byte[]? authSecret = null) =>
        browser.PostAsync(Requests, new { publicKey, secretHash = SHA256.HashData(secret), authSecret = authSecret ?? RandomNumberGenerator.GetBytes(32) });

    public static async Task<BrowserApproval> RequestAsync(Browser browser)
    {
        using var key = Key.Create(KeyAgreementAlgorithm.X25519);
        var publicKey = key.PublicKey.Export(KeyBlobFormat.RawPublicKey);
        var (secret, authSecret) = (RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(32));
        var response = await AskAsync(browser, publicKey, secret, authSecret);
        response.EnsureSuccessStatusCode();
        var view = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new BrowserApproval(view.GetProperty("requestId").GetGuid(), publicKey, secret, authSecret);
    }

    public static BrowserGrant Grant(Guid userId, BrowserApproval approval, long nowMs, params string[] groups) => new(
        userId,
        Guid.NewGuid(),
        1,
        ImmutableArray.Create(approval.PublicKey),
        [.. (groups.Length == 0 ? ["activity", "sleep"] : groups).Order(StringComparer.Ordinal).Select(g => new GrantGroup(g, 1))],
        approval.RequestId,
        nowMs,
        nowMs + TimeSpan.FromDays(30).Ticks / TimeSpan.TicksPerMillisecond);

    /// <summary>The phone's post: one made-up wrap per group of <paramref name="grant"/>.</summary>
    public static object Upload(BrowserApproval approval, byte[] signed, BrowserGrant grant, byte[]? secret = null) => new
    {
        requestId = approval.RequestId,
        secret = secret ?? approval.Secret,
        grant = signed,
        wraps = grant.Groups.Select(g => new
        {
            wrapId = Guid.NewGuid(),
            group = g.Group,
            groupEpoch = g.GroupEpoch,
            enc = RandomNumberGenerator.GetBytes(32),
            ciphertext = RandomNumberGenerator.GetBytes(48),
        }).ToList(),
    };

    public static Task<HttpResponseMessage> PostManifestsAsync(SyntheticPhone phone, params byte[][] manifests) =>
        phone.SendAsync(HttpMethod.Post, "/sync/v1/phone-manifest", body: new { manifests });

    public static Task<HttpResponseMessage> PostGrantAsync(SyntheticPhone phone, object upload) =>
        phone.SendAsync(HttpMethod.Post, PhoneGrants, body: upload);

    public static async Task<string> ReasonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString()!;
}
