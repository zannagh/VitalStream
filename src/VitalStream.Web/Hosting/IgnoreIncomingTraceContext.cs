// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;

namespace VitalStream.Web.Hosting;

/// <summary>
/// Reads and writes no trace headers. Every request starts a trace of its own, so callers cannot choose the trace
/// ids that appear in logs, force sampling, or attach baggage.
/// </summary>
public sealed class IgnoreIncomingTraceContext : DistributedContextPropagator
{
    public override IReadOnlyCollection<string> Fields => [];

    public override void Inject(Activity? activity, object? carrier, PropagatorSetterCallback? setter)
    {
        // Nothing is sent on outgoing calls either.
    }

    public override void ExtractTraceIdAndState(
        object? carrier,
        PropagatorGetterCallback? getter,
        out string? traceId,
        out string? traceState)
    {
        traceId = null;
        traceState = null;
    }

    public override IEnumerable<KeyValuePair<string, string?>>? ExtractBaggage(
        object? carrier,
        PropagatorGetterCallback? getter)
    {
        return null;
    }
}
