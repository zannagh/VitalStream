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

    /// <summary>A span ends just after its response is complete, so a test may have to wait for it.</summary>
    public async Task<string> WaitForAsync(string fragment)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var match = spans.FirstOrDefault(span => span.Contains(fragment, StringComparison.Ordinal));
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), limit.Token);
        }
    }

    public override void OnEnd(Activity data)
    {
        var events = data.Events.SelectMany(e => e.Tags.Select(t => $"{e.Name} {t.Key}={t.Value}"));
        var tags = data.TagObjects.Select(t => $"{t.Key}={t.Value}");
        spans.Enqueue(string.Join(
            ' ',
            [
                $"trace={data.TraceId} parent={data.ParentSpanId}",
                data.DisplayName,
                data.TraceStateString,
                data.StatusDescription,
                .. tags,
                .. events,
            ]));
    }
}
