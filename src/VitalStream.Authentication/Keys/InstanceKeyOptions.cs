// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>Settings under <c>VitalStream:Keys</c>.</summary>
public sealed class InstanceKeyOptions
{
    public const string SectionName = "VitalStream:Keys";

    /// <summary>
    /// Gets or sets the file with the instance pepper and queue-signing key. It must live outside the database and its
    /// backups (a mounted secret or a separate config volume); without it the host does not start.
    /// </summary>
    public string File { get; set; } = "/run/secrets/vitalstream-keys";

    /// <summary>
    /// Gets or sets the file that anchors each account's newest signed manifest (<see cref="ManifestAnchors"/>). It must
    /// be writable and live outside the database and its backups, like the key file; the data volume is the default.
    /// </summary>
    public string AnchorFile { get; set; } = "/var/lib/vitalstream/manifest-anchors.json";

    /// <summary>
    /// Gets or sets the file that lists the paired phones and their keys (<see cref="Devices.DeviceGrants"/>). Writable,
    /// outside the database and its backups, like the anchor file.
    /// </summary>
    public string DeviceGrantFile { get; set; } = "/var/lib/vitalstream/device-grants.json";

    /// <summary>
    /// Gets or sets the file that lists the API credentials allowed to queue writes (<see cref="Writes.WriteGrants"/>).
    /// Writable, outside the database and its backups, like the anchor file.
    /// </summary>
    public string WriteGrantFile { get; set; } = "/var/lib/vitalstream/write-grants.json";

    /// <summary>
    /// Gets or sets the directory of the host's data protection key ring (antiforgery tokens and whatever else the
    /// framework protects). Writable and persistent, outside the database and its backups, on the data volume by
    /// default; the keys in it are encrypted with a key derived from the instance pepper (<see cref="DataProtectionSetup"/>).
    /// The host refuses to start if it cannot create and write to it.
    /// </summary>
    public string DataProtectionDirectory { get; set; } = "/var/lib/vitalstream/data-protection";

    /// <summary>
    /// Gets or sets a value indicating whether the host refuses to start when the anchor file is missing although
    /// accounts have manifests. On by default. Off, it starts, logs an error and marks the anchor lost
    /// (<see cref="ManifestAnchors.IsLost"/>): resets, recoveries and pairing stay refused until the operator deletes the
    /// marker.
    /// </summary>
    public bool RefuseStartWithoutAnchorFile { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the operator allows tagging untagged passkeys and Apple links once more
    /// although the instance has accounts and its anchor file was missing at start or is marked lost (a lost or replaced
    /// data volume). Off by default: then those rows stay untagged and refused. Set it only after checking the rows.
    /// </summary>
    public bool RetagSignInRows { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the host may start although memory cannot be locked, so unlocked keys
    /// could be swapped out. Off by default.
    /// </summary>
    public bool AllowUnlockedMemory { get; set; }
}
