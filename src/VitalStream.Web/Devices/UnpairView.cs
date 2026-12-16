// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>
/// The body of an unpairing that did not happen at once: when a held one takes effect (202), or why it was refused (409
/// <c>recovery_pending</c> or <c>unpair_pending</c>).
/// </summary>
public sealed record UnpairView(DateTimeOffset? DueAt = null, string? Reason = null)
{
    public const string RecoveryPending = "recovery_pending";

    public const string UnpairPending = "unpair_pending";
}
