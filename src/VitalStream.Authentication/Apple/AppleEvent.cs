// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The event inside a verified Apple notification: its type, the user identifier it is about, and a text that
/// identifies the event itself (type, user and event time), so the same event signed again is recognised. Without an
/// event time there is no such text (null): two such events cannot be told apart from two real ones, so only the
/// payload hash dedupes them.
/// </summary>
public sealed record AppleEvent(string? Type, string? Subject, string? Identity)
{
    /// <summary>Apple sends <c>events</c> as a JSON string holding an object; an object is accepted too.</summary>
    public static AppleEvent Read(JsonElement claims)
    {
        if (!claims.TryGetProperty("events", out var events))
        {
            return new AppleEvent(null, null, null);
        }

        if (events.ValueKind == JsonValueKind.Object)
        {
            return From(events);
        }

        if (events.ValueKind != JsonValueKind.String)
        {
            return new AppleEvent(null, null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(events.GetString()!, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object ? From(document.RootElement) : new AppleEvent(null, null, null);
        }
        catch (JsonException)
        {
            return new AppleEvent(null, null, null);
        }
    }

    public override string ToString() => nameof(AppleEvent);

    private static AppleEvent From(JsonElement events)
    {
        var type = JsonWebToken.String(events, "type");
        var subject = JsonWebToken.String(events, "sub");
        var at = events.TryGetProperty("event_time", out var time) && time.ValueKind == JsonValueKind.Number ? time.GetRawText() : null;
        return new AppleEvent(type, subject, at is null ? null : string.Join('\n', "apple-event", type, subject, at));
    }
}
