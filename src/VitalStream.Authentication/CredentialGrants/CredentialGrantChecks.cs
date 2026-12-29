// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.BrowserReaders;
using VitalStream.Authentication.Credentials;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;
using VitalStream.Crypto.ReaderGrants;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>
/// What the server checks of a credential grant (docs/phone-keys.md): it verifies against the pinned identity key, names
/// this credential and its stored receiver key, its key epoch and group epochs are the manifest's, the manifest lists it,
/// and its groups are the credential's (all of them for a webhook, any for a reader). The wraps must cover exactly the
/// grant's groups; the server holds no key that opens them. A write client is approved with a grant of write access,
/// naming its signing key and exactly its groups, and no wraps; any other credential with such a grant is refused
/// (<c>access</c>).
/// </summary>
internal static class CredentialGrantChecks
{
    /// <summary>Whether every field is present and of its size, and the wrap ids are distinct.</summary>
    public static bool HasValidShape(CredentialGrantUpload? upload) =>
        upload is { CredentialId: var id, Grant.Length: > 0 and <= BrowserGrantChecks.MaxGrantBytes, Wraps: { } wraps }
        && id != Guid.Empty
        && wraps.All(w => w is { Group: not null, Enc.Length: ReceiverWraps.EncapsulatedKeySize, Ciphertext.Length: ReceiverWraps.CiphertextSize }
            && w.WrapId != Guid.Empty && w.GroupEpoch <= int.MaxValue)
        && wraps.Select(w => w.WrapId).Distinct().Count() == wraps.Count;

    /// <summary>The grant, verified and matched; or null with the reason it was refused.</summary>
    public static (CredentialGrant? Grant, string? Reason) Verify(ApiCredential credential, byte[] signed, PhoneManifestPin pin, long nowMs)
    {
        CredentialGrant grant;
        try
        {
            grant = CredentialGrantVerifier.Verify(signed, credential.UserId, pin.IdentityPublicKey, nowMs);
        }
        catch (BrowserGrantException e)
        {
            return (null, BrowserGrantChecks.Name(e.Refusal));
        }

        var reason = Mismatch(credential, grant, SHA256.HashData(signed), pin);
        return reason is null ? (grant, null) : (null, reason);
    }

    /// <summary>The groups a grant in force gives the credential: those it names that the credential's scopes allow.</summary>
    public static IReadOnlyList<TypeGroup> Groups(ApiCredential credential, CredentialGrant grant)
    {
        var allowed = CredentialScopes.AllGroups(credential.Scopes);
        return [.. grant.Groups.Select(g => TypeGroupNames.Parse(g.Group)).Where(allowed.Contains)];
    }

    // Why a verified grant does not fit the credential and the pinned manifest, the first reason that applies; null when
    // it fits.
    private static string? Mismatch(ApiCredential credential, CredentialGrant grant, byte[] hash, PhoneManifestPin pin)
    {
        // A write client is approved with a write grant, and nothing else with one.
        if (grant.IsWrite != CredentialScopes.IsPhoneWriter(credential.Scopes, credential.PublicKey))
        {
            return "access";
        }

        if (grant.CredentialId != credential.Id || !grant.ReceiverPublicKey.AsSpan().SequenceEqual(credential.PublicKey))
        {
            return "other_credential";
        }

        if (grant.KeyEpoch != pin.KeyEpoch || grant.KeyEpoch > int.MaxValue)
        {
            return "key_epoch";
        }

        if (!grant.Groups.All(g => pin.Listed.Any(l => l.Group == g.Group && l.GroupEpoch == g.GroupEpoch)))
        {
            return "group_epoch";
        }

        if (!CoversGroups(credential, grant))
        {
            return "groups";
        }

        if (grant.ExpiresAtMs > credential.ExpiresAt.ToUnixTimeMilliseconds())
        {
            return "lifetime";
        }

        return pin.Grants.Any(g => g.GrantId == grant.GrantId && g.Hash.AsSpan().SequenceEqual(hash)) ? null : "not_listed";
    }

    // A webhook sends every group of its scopes, and a write client writes every group of its scopes, so their grants cover
    // exactly those; a reader's may cover fewer.
    private static bool CoversGroups(ApiCredential credential, CredentialGrant grant)
    {
        var writer = grant.IsWrite;
        var allowed = (writer ? CredentialScopes.WriteGroups(credential.Scopes) : CredentialScopes.AllGroups(credential.Scopes))
            .Select(TypeGroupNames.NameOf).ToHashSet(StringComparer.Ordinal);
        var named = grant.Groups.Select(g => g.Group).ToHashSet(StringComparer.Ordinal);
        return writer || CredentialScopes.IsHook(credential.Scopes) ? named.SetEquals(allowed) : named.IsSubsetOf(allowed);
    }
}
