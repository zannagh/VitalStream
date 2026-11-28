// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>A generated passphrase with its offer token. Never prints its values.</summary>
public sealed record PassphraseOfferView(string OfferedPassphrase, string OfferToken)
{
    public override string ToString() => nameof(PassphraseOfferView);
}
