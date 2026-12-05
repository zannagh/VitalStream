// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Authentication.Keys;

/// <summary>Whether the anchor agrees that an account without a stored manifest has none.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Whether an account whose database row holds no manifest really has none, as far as the anchor knows: nothing was
    /// ever anchored for it, or a reset took its keys away at the committed manifest it still records
    /// (<see cref="AnchorEntry.KeysGoneAtCounter"/>) and nothing was proposed since. False, so the caller must say nothing,
    /// when the anchor vouches for a manifest the database lacks (a restore to before it), while the anchor file is lost or
    /// not yet checked at start, for a deleted account, and for a reset recorded before the counter was kept. Changes nothing.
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
                if (Tombstoned(userId))
                {
                    return false;
                }

                var entry = Load().GetValueOrDefault(userId);
                if (entry is null || (entry.Committed is null && entry.Pending.Count == 0))
                {
                    return true;
                }

                return entry.Pending.Count == 0 && entry.KeysGoneAtCounter == entry.Committed!.Counter;
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }
}
