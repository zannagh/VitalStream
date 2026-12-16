// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Manifest;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Web.Tests.Identity;
using static VitalStream.Web.Tests.Devices.PhoneKeyFlows;

namespace VitalStream.Web.Tests.Devices;

/// <summary>
/// The phone turns context data on: it makes the location and device group keys, sends their seals, then signs and sends
/// the change 0 that lists them.
/// </summary>
internal static class ContextGroupFlows
{
    public const string SealsPath = "/sync/v1/phone-manifest/seals";

    public const string ManifestPath = "/sync/v1/phone-manifest";

    public static readonly string[] Groups = ["device", "location"];

    /// <summary>New raw X25519 private keys for the context groups.</summary>
    public static Dictionary<string, byte[]> NewKeys() => Groups.ToDictionary(g => g, _ => NewX25519Private());

    /// <summary>The seals of <paramref name="keys"/> at group epoch 1, as the phone sends them first.</summary>
    public static object SealsBody(IReadOnlyDictionary<string, byte[]> keys) =>
        new { seals = keys.Select(k => Seal(k.Key, 1, PublicOf(k.Value))).ToList() };

    /// <summary>
    /// The change 0 at <paramref name="counter"/> after <paramref name="previous"/> that lists <paramref name="keys"/> at group
    /// epoch 1 beside the moved account's groups, and <paramref name="grants"/>.
    /// </summary>
    public static (byte[] Signed, PhoneManifest Manifest) Change0(
        IdentityHost host, MovedWithClients moved, long counter, byte[] previous, IReadOnlyDictionary<string, byte[]> keys, params byte[][] grants)
    {
        var groups = moved.Change2.Manifest.Groups.Concat(keys.Select(k => new ManifestGroupKey(k.Key, 1, PublicOf(k.Value))));
        return Listing(host, moved, counter, previous, groups, grants);
    }

    /// <summary>
    /// The change 0 at <paramref name="counter"/> after <paramref name="previous"/> that lists exactly <paramref name="groups"/>
    /// and <paramref name="grants"/>, signed with the moved account's identity key.
    /// </summary>
    public static (byte[] Signed, PhoneManifest Manifest) Listing(
        IdentityHost host, MovedWithClients moved, long counter, byte[] previous, IEnumerable<ManifestGroupKey> groups, params byte[][] grants)
    {
        var manifest = moved.Change2.Manifest;
        var now = host.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var listed = grants
            .Select(g => new ManifestGrant(CredentialGrantVerifier.Verify(g, moved.UserId, manifest.IdentityPublicKey, now).GrantId, SHA256.HashData(g)))
            .OrderBy(g => g.GrantId.ToString("N"), StringComparer.Ordinal)
            .ToList();
        var next = manifest with
        {
            Counter = counter, SignedAtMs = now, PreviousHash = SHA256.HashData(previous), Change = KeyChange.None,
            PreviousIdentityPublicKey = [], PreviousIdentitySignature = [], Grants = listed,
            Groups = [.. groups.OrderBy(g => g.Group, StringComparer.Ordinal)],
        };
        using var identity = SigningKeys.FromSeed(moved.Change2.IdentitySeed);
        return (PhoneManifestSigner.Sign(next, identity), next);
    }

    public static Task<HttpResponseMessage> PostManifestAsync(MovedWithClients moved, params byte[][] signed) =>
        moved.Phone.SendAsync(HttpMethod.Post, ManifestPath, body: new { manifests = signed });

    /// <summary>
    /// Turns context data on after <paramref name="previous"/> (the change 2 unless named): seals, then the change 0. The
    /// returned account's manifest is that change 0, and its group keys include the new ones.
    /// </summary>
    public static async Task<MovedWithClients> TurnOnAsync(
        IdentityHost host, MovedWithClients moved, long? counter = null, byte[]? previous = null, params byte[][] grants)
    {
        var keys = NewKeys();
        using (var sealsSent = await moved.Phone.SendAsync(HttpMethod.Post, SealsPath, body: SealsBody(keys)))
        {
            Assert.Equal(HttpStatusCode.NoContent, sealsSent.StatusCode);
        }

        var (signed, manifest) = Change0(host, moved, counter ?? moved.Change2.Manifest.Counter + 1, previous ?? moved.Change2.Signed, keys, grants);
        using (var sent = await PostManifestAsync(moved, signed))
        {
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        var groupKeys = new Dictionary<string, byte[]>(moved.Change2.GroupKeys ?? new Dictionary<string, byte[]>());
        foreach (var (group, key) in keys)
        {
            groupKeys[group] = key;
        }

        return moved with { Change2 = moved.Change2 with { Signed = signed, Manifest = manifest, GroupKeys = groupKeys } };
    }
}
