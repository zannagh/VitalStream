// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Apple's server-to-server notifications (<c>{"payload": "&lt;JWT&gt;"}</c>). For now they are verified like an
/// identity token (signature, issuer, audience = the bundle id or the Services ID) and only their event type is logged;
/// acting on them (account deletion, consent revoked) comes with account deletion. Nothing else of the payload, the
/// user identifier or an address included, reaches a log.
/// </summary>
public sealed partial class AppleNotifications(
    AppleTokenValidator validator,
    IOptions<AppleOptions> options,
    IOptions<AppleSecrets> secrets,
    ILogger<AppleNotifications> logger)
{
    public const string Category = "VitalStream.Authentication.Apple.AppleNotifications";

    public const string OtherType = "other";

    /// <summary>The event types Apple documents; anything else is logged as <see cref="OtherType"/>.</summary>
    public static readonly IReadOnlySet<string> KnownTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "email-disabled", "email-enabled", "consent-revoked", "account-delete", "account-deleted",
    };

    /// <summary>True if the notification verified (and its type was logged); false if it was refused.</summary>
    public async Task<bool> ReceiveAsync(string? payload, CancellationToken cancellationToken)
    {
        string[] audiences = [options.Value.AppBundleId, secrets.Value.ServicesId ?? options.Value.AppBundleId];
        if (await validator.ValidateNotificationAsync(payload, audiences, cancellationToken) is not { } claims)
        {
            return false;
        }

        var type = EventType(claims);
        LogReceived(type is not null && KnownTypes.Contains(type) ? type : OtherType);
        return true;
    }

    // Apple sends "events" as a JSON string holding an object; an object is accepted too.
    private static string? EventType(JsonElement claims)
    {
        if (!claims.TryGetProperty("events", out var events))
        {
            return null;
        }

        if (events.ValueKind == JsonValueKind.Object)
        {
            return JsonWebToken.String(events, "type");
        }

        if (events.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(events.GetString()!, new JsonDocumentOptions { MaxDepth = 8 });
            return document.RootElement.ValueKind == JsonValueKind.Object ? JsonWebToken.String(document.RootElement, "type") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Apple notification received ({EventType})")]
    private partial void LogReceived(string eventType);
}
