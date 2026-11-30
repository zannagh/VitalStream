// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>
/// <c>account.json</c> of an export: the account, its keys as stored (sealed, never opened by the server), and its
/// phones and API credentials. <see cref="RecoveryWrap"/> opens the root key with the recovery code; the root key opens
/// <see cref="WrappedIdentityKey"/> and every <see cref="GroupKeys"/> entry; the group keys open the data keys.
/// </summary>
public sealed record ExportAccount(
    string Format,
    string Suite,
    Guid UserId,
    string Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExportedAt,
    int KeyEpoch,
    string? ConsentVersion,
    DateTimeOffset? ConsentedAt,
    byte[]? IdentityPublicKey,
    byte[]? WrappedIdentityKey,
    byte[]? Manifest,
    ExportWrap? RecoveryWrap,
    IReadOnlyList<ExportGroupKey> GroupKeys,
    IReadOnlyList<ExportDevice> Devices,
    IReadOnlyList<ExportCredential> Credentials);
