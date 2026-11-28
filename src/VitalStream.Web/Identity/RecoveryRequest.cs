// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>A recovery: the recovery code and the new passphrase (or the offered one with its token). Never prints its values.</summary>
public sealed record RecoveryRequest(string? RecoveryCode, string? Passphrase, string? OfferToken)
{
    public override string ToString() => nameof(RecoveryRequest);
}
