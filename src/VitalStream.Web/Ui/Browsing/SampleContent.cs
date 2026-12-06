// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// The stored-content column of a sample: points of a series or route are never shown, other text at most
/// <see cref="ShownChars"/> UTF-16 units. The browser's pages do the same (wwwroot/js/sealed/format.js).
/// </summary>
public static class SampleContent
{
    public const int ShownChars = 200;

    public const string PointsHidden = "Points are not shown here.";

    /// <summary>The column's text for <paramref name="payload"/>, which the server may already have <paramref name="shortened"/>.</summary>
    public static string Text(string payload, bool shortened)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (PayloadSummary.HidesContent(payload))
        {
            return PointsHidden;
        }

        return payload.Length > ShownChars || shortened ? PayloadText.Prefix(payload, ShownChars) + " (shortened)" : payload;
    }
}
