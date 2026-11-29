// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui;

/// <summary>
/// The fields of choosing a passphrase: the suggested one with its offer token, or an own one typed twice. Bound from a
/// form, so the setters are public. Never prints its values.
/// </summary>
public sealed class NewPassphraseForm
{
    public bool UseSuggested { get; set; }

    public string? Suggested { get; set; }

    public string? OfferToken { get; set; }

    public string? Passphrase { get; set; }

    public string? Repeat { get; set; }

    /// <summary>
    /// The chosen passphrase, with the offer token when it is the suggested one. False when the two typed ones differ or
    /// nothing was chosen; whether it is strong enough is the handler's call.
    /// </summary>
    public bool TryChoose(out string passphrase, out string? offerToken)
    {
        offerToken = UseSuggested ? OfferToken : null;
        passphrase = (UseSuggested ? Suggested : Passphrase) ?? string.Empty;
        return passphrase.Length > 0 && (UseSuggested || string.Equals(Passphrase, Repeat, StringComparison.Ordinal));
    }

    public override string ToString() => nameof(NewPassphraseForm);
}
