// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTelemetry;

namespace VitalStream.Web.Tests;

/// <summary>Sees each span as an exporter would, and keeps every text it could send.</summary>
internal sealed class SpanCapture : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<string> spans = new();

    public int Count => spans.Count;

    public string Text => string.Join('\n', spans);

    public override void OnEnd(Activity data)
    {
        var events = data.Events.SelectMany(e => e.Tags.Select(t => $"{e.Name} {t.Key}={t.Value}"));
        var tags = data.TagObjects.Select(t => $"{t.Key}={t.Value}");
        spans.Enqueue(string.Join(
            ' ',
            [data.DisplayName, data.TraceStateString, data.StatusDescription, .. tags, .. events]));
    }
}
