// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>
/// Starts account setup. <see cref="OfferToken"/> is set when the passphrase is the generated one the server offered.
/// Holds the passphrase, so it never prints its values.
/// </summary>
public sealed record SetupStart(string? Name, bool Consent, string? ConsentVersion, string? Passphrase, string? OfferToken)
{
    public override string ToString() => nameof(SetupStart);
}
