// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Buffers;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace VitalStream.Web.Logging;

/// <summary>
/// Builds one JSON log line from parts that are safe by construction. It never asks the log call for its rendered
/// message and never reads scopes or exception messages, because any of those can carry request data.
/// </summary>
public static class LogLineFormatter
{
    private const string TemplateKey = "{OriginalFormat}";

    public static string Format(
        LogLevel level,
        string category,
        EventId eventId,
        object? state,
        Exception? exception)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteString("timestamp", DateTimeOffset.UtcNow);
            json.WriteString("level", level.ToString());
            json.WriteString("category", category);
            json.WriteNumber("eventId", eventId.Id);
            WriteState(json, category, state as IReadOnlyList<KeyValuePair<string, object?>>);
            WriteTrace(json, Activity.Current);
            ExceptionWriter.Write(json, exception);
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    /// <summary>
    /// A template is constant text only if the caller wrote it that way. CA2254 enforces that for this code base,
    /// and the framework follows it; other libraries are not trusted to, so their templates are left out.
    /// </summary>
    private static bool HasTrustedTemplate(string category)
    {
        return category.StartsWith("VitalStream.", StringComparison.Ordinal) ||
               category.StartsWith("Microsoft.", StringComparison.Ordinal) ||
               category.StartsWith("System.", StringComparison.Ordinal);
    }

    private static void WriteState(
        Utf8JsonWriter json,
        string category,
        IReadOnlyList<KeyValuePair<string, object?>>? values)
    {
        foreach (var (name, value) in values ?? [])
        {
            if (name == TemplateKey)
            {
                if (HasTrustedTemplate(category) && value is string template)
                {
                    json.WriteString("template", template);
                }
            }
            else if (AllowedLogFields.IsAllowed(category, name, value))
            {
                json.WritePropertyName(name);
                JsonSerializer.Serialize(json, value, value.GetType());
            }
        }
    }

    private static void WriteTrace(Utf8JsonWriter json, Activity? activity)
    {
        if (activity is { IdFormat: ActivityIdFormat.W3C })
        {
            json.WriteString("traceId", activity.TraceId.ToHexString());
            json.WriteString("spanId", activity.SpanId.ToHexString());
        }
    }
}
