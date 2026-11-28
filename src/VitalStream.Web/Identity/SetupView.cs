// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>
/// What the setup page needs: whether the account still needs its keys, the consent text, and a generated passphrase
/// with its offer token. Holds a passphrase, so it never prints its values.
/// </summary>
public sealed record SetupView(bool Required, string Name, string? ConsentVersion, string? ConsentText, string? OfferedPassphrase, string? OfferToken)
{
    public override string ToString() => nameof(SetupView);
}
