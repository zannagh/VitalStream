// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// Which accounts may move to phone keys (<c>VitalStream:PhoneMoves:AllowedAccounts</c>, account ids). Empty by default:
/// moves are off. A moved account keeps syncing under its phone's keys; a lost phone is replaced by recovering the keys
/// with the recovery kit on another phone after a 24-hour wait. The data is lost only if both the phone and the kit are
/// gone (docs/phone-keys.md).
/// </summary>
public sealed class PhoneMoveOptions
{
    public const string SectionName = "VitalStream:PhoneMoves";

    public List<Guid> AllowedAccounts { get; } = [];

    public bool Allows(Guid userId) => AllowedAccounts.Contains(userId);
}
