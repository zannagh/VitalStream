// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>Removed passkeys, kept in the anchor file outside Postgres.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>
    /// Records that the passkey is removed; call before its row is deleted. Throws <see cref="IOException"/> when the file
    /// cannot be written durably, so a removal is never reported that the anchor does not hold.
    /// </summary>
    public void RemovePasskey(Guid userId, Guid passkeyId) =>
        ChangeOrAdd(userId, entry => !entry.RemovedPasskeys.Contains(passkeyId), entry => entry.RemovedPasskeys.Add(passkeyId));

    /// <summary>Whether the owner removed this passkey.</summary>
    public bool IsPasskeyRemoved(Guid userId, Guid passkeyId)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.RemovedPasskeys.Contains(passkeyId) == true;
        }
    }
}
