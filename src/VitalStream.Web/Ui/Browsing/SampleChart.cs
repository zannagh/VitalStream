// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using System.Text;
using VitalStream.Authentication.Browsing;

namespace VitalStream.Web.Ui.Browsing;

/// <summary>
/// A line chart drawn on the server: SVG paths only, built from numbers, so nothing of a payload's text reaches the
/// drawing. Time runs left to right. Never prints its values.
/// </summary>
public sealed record SampleChart(string Line, string Points, double Lowest, double Highest, string Unit, int Count, long FirstUs, long LastUs)
{
    public const int Width = 600;

    public const int Height = 200;

    private const double Margin = 6;

    /// <summary>
    /// The chart of the samples that carry a number, or null when there are fewer than two, their units differ, or the
    /// numbers are too far apart to scale.
    /// </summary>
    public static SampleChart? For(IReadOnlyList<DecryptedSample> samples)
    {
        var points = samples.Select(s => (At: s.StartUs, Value: SampleValue.Read(s.Payload)))
            .Where(p => p.Value is not null)
            .Select(p => (p.At, p.Value!.Number, p.Value.Unit))
            .ToList();
        if (points.Count < 2 || points.Any(p => p.Unit != points[0].Unit))
        {
            return null;
        }

        var (lowest, highest) = (points.Min(p => p.Number), points.Max(p => p.Number));
        var (first, last) = (points.Min(p => p.At), points.Max(p => p.At));
        var spread = highest - lowest;
        if (!double.IsFinite(spread))
        {
            return null;
        }

        var line = new StringBuilder();
        var dots = new StringBuilder();
        foreach (var point in points)
        {
            var across = last == first ? 0.5 : ((double)point.At - first) / ((double)last - first);
            var up = spread > 0 ? (point.Number - lowest) / spread : 0.5;
            var at = string.Create(
                CultureInfo.InvariantCulture,
                $"{Margin + (across * (Width - (2 * Margin))):0.##} {Height - Margin - (up * (Height - (2 * Margin))):0.##}");
            line.Append(line.Length == 0 ? 'M' : 'L').Append(at);
            dots.Append('M').Append(at).Append("h0");
        }

        return new SampleChart(line.ToString(), dots.ToString(), lowest, highest, points[0].Unit, points.Count, first, last);
    }

    public override string ToString() => nameof(SampleChart);
}
