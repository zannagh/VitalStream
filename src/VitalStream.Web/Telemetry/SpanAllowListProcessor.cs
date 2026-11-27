// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using OpenTelemetry;

namespace VitalStream.Web.Telemetry;

/// <summary>
/// Strips a finished span down to allow-listed tags before any exporter sees it. This drops, among others, the URL
/// path and query, database statements, client address, user agent and Host header.
/// </summary>
public sealed class SpanAllowListProcessor : BaseProcessor<Activity>
{
    public const int MaxValueLength = 256;

    private static readonly HashSet<string> AllowedTags = new(StringComparer.Ordinal)
    {
        "error.type",
        "http.request.method",
        "http.response.status_code",
        "http.route",
        "network.protocol.version",
        "url.scheme",
    };

    public override void OnEnd(Activity data)
    {
        // The enumerator walks the live list, so take a copy before changing tags.
        foreach (var (key, value) in data.TagObjects.ToArray())
        {
            if (!AllowedTags.Contains(key))
            {
                data.SetTag(key, null);
            }
            else if (value is string { Length: > MaxValueLength } text)
            {
                data.SetTag(key, text[..MaxValueLength]);
            }
        }

        // Both can carry free text: the caller sends tracestate, and a status description is often a message.
        data.TraceStateString = null;
        data.SetStatus(data.Status);

        // Events and links cannot be edited, so a span that has any is withheld: exporters skip unrecorded spans.
        if (data.Events.Any() || data.Links.Any())
        {
            data.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
        }
    }
}
