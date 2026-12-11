// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.PhoneSetup;

/// <summary>
/// The one rule for an account that waits for its first phone: set to phone keys and awaiting a phone in the database,
/// with no keys, manifest or pin there, and the anchor holding its opt-in with nothing anchored since
/// (<see cref="ManifestAnchors.HoldsPhoneOptInWithoutManifest"/>; a reset alone, which also leaves no manifest, is not
/// enough). A database writer who flips a row to this state gets nowhere for an
/// account whose opt-in the anchor never recorded.
/// </summary>
public static class PhoneSetupAccount
{
    public static bool Waits(User user, ManifestAnchors anchors) =>
        InSetup(user, anchors) && user.AccountState == AccountState.AwaitingPhone;

    /// <summary>The same, in either state before ready: awaiting its phone, or with one enrolled that has not finished.</summary>
    public static bool InSetup(User user, ManifestAnchors anchors)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(anchors);
        var keyless = user.Manifest is null && user.IdentityPublicKey is null && user.WrappedIdentityKey is null && user.PhonePin is null;
        return keyless && user.KeyAuthority == KeyAuthority.Phone && user.AccountState != AccountState.Ready
            && anchors.HoldsPhoneOptInWithoutManifest(user.Id);
    }
}
