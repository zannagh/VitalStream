// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.PhoneSetup;

/// <summary>The setup QR's text (<c>vs-setup</c>, holding a single-use code) and when its code expires.</summary>
public sealed record SetupQrView(string Qr, DateTimeOffset ExpiresAt)
{
    public override string ToString() => nameof(SetupQrView);
}
