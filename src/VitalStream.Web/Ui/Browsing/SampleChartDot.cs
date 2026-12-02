// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>One point of a <see cref="SampleChart"/>: where it is drawn, and the number and time it stands for.</summary>
public sealed record SampleChartDot(double X, double Y, double Number, long AtUs)
{
    /// <summary>The position as attribute text: always a point as the decimal separator, whatever the culture.</summary>
    public string XText => X.ToString("0.##", CultureInfo.InvariantCulture);

    /// <inheritdoc cref="XText"/>
    public string YText => Y.ToString("0.##", CultureInfo.InvariantCulture);

    public override string ToString() => nameof(SampleChartDot);
}
