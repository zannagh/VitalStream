// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>The field rules of a grant of any kind; anything else about it is checked by its verifier.</summary>
internal static class BrowserGrantRules
{
    /// <exception cref="BrowserGrantException"><see cref="BrowserGrantRefusal.Malformed"/> when a rule is broken.</exception>
    public static void Validate(GrantFields grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var ok = grant.UserId != Guid.Empty
            && grant.GrantId != Guid.Empty
            && grant.SubjectId != Guid.Empty
            && grant.KeyEpoch is >= 1 and <= BrowserGrant.MaxEpoch
            && grant.IssuedAtMs >= 1
            && !grant.ReceiverPublicKey.IsDefault
            && HasValidKey(grant)
            && HasValidGroups(grant.Groups);
        if (!ok)
        {
            throw new BrowserGrantException(BrowserGrantRefusal.Malformed);
        }
    }

    // A reading grant names an X25519 receiver key. Only a credential grant may give write access, and then names the
    // write client's Ed25519 signing key instead.
    private static bool HasValidKey(GrantFields grant) => grant.Access switch
    {
        BrowserGrant.Access => PublicKeyRules.IsAcceptableX25519(grant.ReceiverPublicKey.AsSpan()),
        CredentialGrant.WriteAccess => grant.Kind == CredentialGrant.Kind && PublicKeyRules.IsAcceptableEd25519(grant.ReceiverPublicKey.AsSpan()),
        _ => false,
    };

    // Known names, strictly ascending (so none twice), each at an epoch from 1 to the largest, and at least one.
    private static bool HasValidGroups(IReadOnlyList<GrantGroup>? groups)
    {
        if (groups is not { Count: > 0 })
        {
            return false;
        }

        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (group is null || !Vs1TypeGroups.Groups.Contains(group.Group) || group.GroupEpoch is < 1 or > BrowserGrant.MaxEpoch
                || (i > 0 && string.CompareOrdinal(groups[i - 1].Group, group.Group) >= 0))
            {
                return false;
            }
        }

        return true;
    }
}
