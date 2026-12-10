// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Authentication.Keys;

/// <summary>Whether the anchor agrees that an account without a stored manifest has none.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Whether an account whose database row holds no manifest really has none, as far as the anchor knows: it opted in to
    /// phone keys through this server while nothing was anchored for it (<see cref="AnchorEntry.PhoneOptInAt"/>), or a
    /// reset took its keys away at the committed manifest it still records (<see cref="AnchorEntry.KeysGoneAtCounter"/>),
    /// and nothing, in either format, was proposed or committed since. An account the anchor has no entry for is never
    /// taken as one without a manifest: the anchor records an account only once it is first checked, so a database writer
    /// could otherwise remove the manifest of an account that was never checked since the anchor file began. False as well
    /// while the anchor file is lost or not yet checked at start, and for a deleted account. Changes nothing.
    /// </summary>
    public bool HoldsNoManifest(Guid userId)
    {
        if (IsLost || !StartCheck.IsCompleted)
        {
            return false;
        }

        lock (gate)
        {
            try
            {
                return !Tombstoned(userId) && NoManifest(Load().GetValueOrDefault(userId));
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Whether the account's opt-in to phone keys is recorded here (and not cleared by a reset since), and the anchor
    /// still holds that it has no manifest (<see cref="HoldsNoManifest"/>): what an account waiting for its first phone
    /// needs, since a reset alone also leaves "no manifest". Changes nothing.
    /// </summary>
    public bool HoldsPhoneOptInWithoutManifest(Guid userId)
    {
        if (!HoldsNoManifest(userId))
        {
            return false;
        }

        lock (gate)
        {
            try
            {
                return Load().GetValueOrDefault(userId)?.PhoneOptInAt is not null;
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }

    // Under the lock. A phone genesis proposed before as retry, whose commit never showed, is not counted.
    private static bool NoManifest(AnchorEntry? entry, PhoneAnchor? retry = null)
    {
        if (entry is null || entry.Pending.Count > 0 || entry.PhoneCommitted is not null
            || entry.PhonePending.Any(p => retry is null || !SamePhone(p, retry)))
        {
            return false;
        }

        return entry.Committed is null
            ? entry.PhoneOptInAt is not null || entry.KeysGoneAtCounter == 0
            : entry.KeysGoneAtCounter == entry.Committed.Counter;
    }
}
