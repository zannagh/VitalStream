// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

/// <summary>What the owner asks a new credential to be allowed.</summary>
/// <param name="Name">The consumer's name, shown in lists and notices.</param>
/// <param name="ReadGroups">Groups whose data it may read; it gets their keys and no others.</param>
/// <param name="Writes">Groups (standard-tier types) or single restricted types it may queue writes for.</param>
/// <param name="ReadsOwnWrites">Whether it may read the status of its own queued writes.</param>
/// <param name="ConsentedRestrictedTypes">The restricted types the owner consented to; must name exactly those in <paramref name="Writes"/>.</param>
/// <param name="ConfirmedReadGroups">The location and device groups the owner confirmed it may read (like the web form's tick boxes); required for each of them in <paramref name="ReadGroups"/>.</param>
/// <param name="ExpiresInDays">Days until it expires; 90 when not given, at most 365.</param>
/// <param name="PublicKey">The client's X25519 public key (base64); needed exactly when it reads.</param>
/// <param name="SigningKey">A write client's Ed25519 public key (base64), with which it signs each write; needed exactly
/// for a write client of an account whose phone holds the keys, and refused otherwise.</param>
public sealed record CredentialRequest(
    string? Name,
    IReadOnlyList<string>? ReadGroups,
    IReadOnlyList<string>? Writes,
    bool ReadsOwnWrites,
    IReadOnlyList<string>? ConsentedRestrictedTypes,
    int? ExpiresInDays,
    string? PublicKey = null,
    IReadOnlyList<string>? ConfirmedReadGroups = null,
    string? SigningKey = null)
{
    public override string ToString() => nameof(CredentialRequest);
}
