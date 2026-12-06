// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Keys;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Crypto.ReaderGrants;

/// <summary>The field rules of a browser grant; anything else about it is checked by <see cref="BrowserGrantVerifier"/>.</summary>
internal static class BrowserGrantRules
{
    /// <exception cref="BrowserGrantException"><see cref="BrowserGrantRefusal.Malformed"/> when a rule is broken.</exception>
    public static void Validate(BrowserGrant grant)
    {
        ArgumentNullException.ThrowIfNull(grant);
        var ok = grant.UserId != Guid.Empty
            && grant.GrantId != Guid.Empty
            && grant.RequestId != Guid.Empty
            && grant.KeyEpoch is >= 1 and <= BrowserGrant.MaxEpoch
            && grant.IssuedAtMs >= 1
            && !grant.ReceiverPublicKey.IsDefault
            && PublicKeyRules.IsAcceptableX25519(grant.ReceiverPublicKey.AsSpan())
            && HasValidGroups(grant.Groups);
        if (!ok)
        {
            throw new BrowserGrantException(BrowserGrantRefusal.Malformed);
        }
    }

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
