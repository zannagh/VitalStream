// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>
/// One account's anchor: the newest manifest known to be committed, and manifests signed since whose commit has not
/// been confirmed yet (oldest first, a few at most).
/// </summary>
public sealed class AnchorEntry
{
    public ManifestAnchor? Committed { get; set; }

    public List<ManifestAnchor> Pending { get; set; } = [];
}
