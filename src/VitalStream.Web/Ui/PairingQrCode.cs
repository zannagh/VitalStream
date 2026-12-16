// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Net.Codecrete.QrCodeGenerator;

namespace VitalStream.Web.Ui;

/// <summary>
/// A setup or recovery QR code drawn on the server: the side length in modules and the SVG path of the dark ones.
/// It holds a single-use code, so it never prints itself.
/// </summary>
public sealed record PairingQrCode(int Size, string Path)
{
    private const int Border = 4;

    /// <summary>Any single-use text as a QR code, such as a setup or recovery QR's JSON.</summary>
    public static PairingQrCode ForText(string text)
    {
        var code = QrCode.EncodeText(text, QrCode.Ecc.Medium);
        return new PairingQrCode(code.Size + (2 * Border), code.ToGraphicsPath(Border));
    }

    public override string ToString() => nameof(PairingQrCode);
}
