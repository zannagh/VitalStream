// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>A new passphrase; <see cref="OfferToken"/> is set when it is the generated one offered. Never prints its values.</summary>
public sealed record PassphraseChangeRequest(string? Passphrase, string? OfferToken)
{
    public override string ToString() => nameof(PassphraseChangeRequest);
}
