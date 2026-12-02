// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Ui.Browsing;

/// <summary>One point of a <see cref="SampleChart"/>: where it is drawn, and the number and time it stands for.</summary>
public sealed record SampleChartDot(double X, double Y, double Number, long AtUs)
{
    public override string ToString() => nameof(SampleChartDot);
}
