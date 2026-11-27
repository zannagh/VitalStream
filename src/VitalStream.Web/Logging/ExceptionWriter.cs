// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Web.Logging;

/// <summary>Writes exception types and stack frames. Messages and <see cref="Exception.Data"/> are left out.</summary>
public static class ExceptionWriter
{
    private const int MaxExceptions = 8;

    public static void Write(Utf8JsonWriter json, Exception? exception)
    {
        if (exception is null)
        {
            return;
        }

        json.WriteStartArray("exceptions");
        var pending = new Queue<Exception>([exception]);
        for (var written = 0; written < MaxExceptions && pending.TryDequeue(out var current); written++)
        {
            json.WriteStartObject();
            json.WriteString("type", current.GetType().FullName);
            json.WriteString("stackTrace", current.StackTrace);
            json.WriteEndObject();
            EnqueueInner(pending, current);
        }

        json.WriteEndArray();
    }

    private static void EnqueueInner(Queue<Exception> pending, Exception exception)
    {
        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                pending.Enqueue(inner);
            }
        }
        else if (exception.InnerException is { } inner)
        {
            pending.Enqueue(inner);
        }
    }
}
