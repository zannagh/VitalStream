// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// One account's anchor: the newest manifest known to be committed, and manifests signed since whose commit has not
/// been confirmed yet (oldest first, a few at most); and the account's reset as far as this server saw it: when one was
/// requested, and whether one was carried out after its delay, which alone lets a new identity key without a
/// cross-signature be anchored.
/// </summary>
public sealed class AnchorEntry
{
    public ManifestAnchor? Committed { get; set; }

    public List<ManifestAnchor> Pending { get; set; } = [];

    /// <summary>Gets or sets when a reset was requested through this server; null when none waits.</summary>
    public DateTimeOffset? ResetRequestedAt { get; set; }

    /// <summary>Gets or sets a value indicating whether a reset was carried out after its delay and the new keys' manifest is not committed yet.</summary>
    public bool NewIdentityAllowed { get; set; }
}
