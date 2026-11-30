// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Apple's server-to-server notifications (<c>{"payload": "&lt;JWT&gt;"}</c>), verified like an identity token
/// (signature, issuer, audience = the bundle id or the Services ID). One issued more than <see cref="MaxAge"/> ago is
/// refused, and one already acted on does nothing again: by the hash of its payload, and, when it carries an event time,
/// of its event's type, user and time (<see cref="AppleNotificationLog"/>). For a user identifier with a verified link:
/// <c>consent-revoked</c> unlinks and signs the account out (<see cref="AppleConsent"/>), never deletes anything;
/// <c>account-delete</c> (and <c>account-deleted</c>) asks for the account's deletion with the usual grace
/// (<see cref="AccountDeletion"/>), which the owner can cancel, never deletes at once. Only the event type is logged:
/// nothing else of the payload, the user identifier or an address included.
/// </summary>
public sealed partial class AppleNotifications(
    AppleTokenValidator validator,
    AppleNotificationLog seen,
    IServiceScopeFactory scopes,
    IOptions<AppleOptions> options,
    IOptions<AppleSecrets> secrets,
    TimeProvider time,
    ILogger<AppleNotifications> logger)
{
    public const string Category = "VitalStream.Authentication.Apple.AppleNotifications";

    public const string OtherType = "other";

    /// <summary>How old a notification may be (by its <c>iat</c>) to be acted on.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(10);

    /// <summary>The event types Apple documents; anything else is logged as <see cref="OtherType"/>.</summary>
    public static readonly IReadOnlySet<string> KnownTypes = new HashSet<string>(StringComparer.Ordinal)
    {
        "email-disabled", "email-enabled", "consent-revoked", "account-delete", "account-deleted",
    };

    private readonly SemaphoreSlim one = new(1, 1);

    /// <summary>True if the notification verified (and was acted on, or had been); false if it was refused.</summary>
    public async Task<bool> ReceiveAsync(string? payload, CancellationToken cancellationToken)
    {
        string[] audiences = [options.Value.AppBundleId, secrets.Value.ServicesId ?? options.Value.AppBundleId];
        if (await validator.ValidateNotificationAsync(payload, audiences, cancellationToken) is not { } claims)
        {
            return false;
        }

        if (JsonWebToken.Time(claims, "iat") is not { } issued || issued < time.GetUtcNow() - MaxAge)
        {
            LogStale();
            return false;
        }

        var notice = AppleEvent.Read(claims);
        var type = notice.Type is { } named && KnownTypes.Contains(named) ? named : OtherType;
        LogReceived(type);
        Guid[] keys = notice.Identity is { } identity
            ? [AppleNotificationLog.KeyOf(payload!), AppleNotificationLog.KeyOf(identity)]
            : [AppleNotificationLog.KeyOf(payload!)];
        await one.WaitAsync(cancellationToken);
        try
        {
            if (keys.Any(seen.Contains))
            {
                LogRepeated();
                return true;
            }

            await ActAsync(type, notice.Subject, cancellationToken);
            seen.Record(keys);
            return true;
        }
        finally
        {
            one.Release();
        }
    }

    private async Task ActAsync(string type, string? subject, CancellationToken cancellationToken)
    {
        if (subject is null || type is not ("consent-revoked" or "account-delete" or "account-deleted"))
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        if (await services.GetRequiredService<AppleAccounts>().FindVerifiedLinkAsync(subject, cancellationToken) is not { } link)
        {
            return;
        }

        if (type == "consent-revoked")
        {
            await services.GetRequiredService<AppleConsent>().RevokedAsync(link, cancellationToken);
            return;
        }

        await services.GetRequiredService<AccountDeletion>().RequestAsync(link.UserId, NoticeKind.DeletionRequestedByApple, cancellationToken);
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "Apple notification received ({EventType})")]
    private partial void LogReceived(string eventType);

    [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "An Apple notification older than allowed was refused")]
    private partial void LogStale();

    [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "An Apple notification already acted on was received again")]
    private partial void LogRepeated();
}
