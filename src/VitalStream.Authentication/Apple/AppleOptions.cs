// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Settings under <c>VitalStream:Apple</c>. The secrets (key, key id, team id, Services ID) are not here: they come
/// from the environment, see <see cref="AppleSecrets"/>.
/// </summary>
public sealed class AppleOptions
{
    public const string SectionName = "VitalStream:Apple";

    /// <summary>Gets or sets a value indicating whether Sign in with Apple is offered. Off by default; off, its endpoints do not exist.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the iOS app's bundle id, the audience of identity tokens the app sends.</summary>
    public string AppBundleId { get; set; } = "me.zannagh.vitalstream";

    /// <summary>
    /// Gets or sets the directory of the key ring that seals sign-in state. It must be writable, persistent and outside
    /// the database and its backups; the data volume is the default. The key ring is encrypted with a key derived from
    /// the instance pepper.
    /// </summary>
    public string KeyRingDirectory { get; set; } = "/var/lib/vitalstream/apple-keyring";
}
