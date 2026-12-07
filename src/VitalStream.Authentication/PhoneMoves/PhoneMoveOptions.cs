// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Which accounts may move to phone keys (<c>VitalStream:PhoneMoves:AllowedAccounts</c>, account ids). Empty by default:
/// moves are off. Only synthetic test accounts belong here until the recovery flow exists: a phone whose Secure Enclave
/// key is lost loses the account's data (docs/phone-keys.md).
/// </summary>
public sealed class PhoneMoveOptions
{
    public const string SectionName = "VitalStream:PhoneMoves";

    public List<Guid> AllowedAccounts { get; } = [];

    public bool Allows(Guid userId) => AllowedAccounts.Contains(userId);
}
