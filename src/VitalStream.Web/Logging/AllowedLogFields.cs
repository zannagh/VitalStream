// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics.CodeAnalysis;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Apple;
using VitalStream.Authentication.Credentials;
using VitalStream.Authentication.Devices;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Push;
using VitalStream.Authentication.Sessions;
using VitalStream.Authentication.Uploads;
using VitalStream.Authentication.Webhooks;
using VitalStream.Authentication.Writes;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Logging;

/// <summary>
/// The only values that may reach a log. A value is written only if its logger category, its name and its content
/// all match. Before adding an entry, make sure it can never carry health data, a secret or client-chosen text.
/// </summary>
public static class AllowedLogFields
{
    private const string LifetimeCategory = "Microsoft.Hosting.Lifetime";

    private static readonly Dictionary<(string Category, string Name), Func<object, bool>> Rules = new()
    {
        [(RequestLogMiddleware.Category, "RequestMethod")] = value => value is string text && IsKnownMethod(text),
        [(RequestLogMiddleware.Category, "RouteTemplate")] = value => value is string,
        [(RequestLogMiddleware.Category, "StatusCode")] = value => value is int and >= 100 and <= 599,
        [(RequestLogMiddleware.Category, "ElapsedMilliseconds")] = value => value is long and >= 0,
        [(CrashReport.Category, "ThrownType")] = value => value is string,
        [(SetupTokenIssuer.Category, "ThrownType")] = value => value is string,
        [(ExpiredRowPurge.Category, "ThrownType")] = value => value is string,
        [(KeyVaultSweeper.Category, "ThrownType")] = value => value is string,
        [(ResetWorker.Category, "ThrownType")] = value => value is string,
        [(DeletionWorker.Category, "ThrownType")] = value => value is string,
        [(UnfinishedAccountSweeper.Category, "ThrownType")] = value => value is string,
        [(AppleDeletionHook.Category, "ThrownType")] = value => value is string,
        [(DeletedSamplePurge.Category, "ThrownType")] = value => value is string,
        [(DeviceGrantSweep.Category, "ThrownType")] = value => value is string,
        [(WriteGrantSweep.Category, "ThrownType")] = value => value is string,
        [(WriteQueueSweeper.Category, "ThrownType")] = value => value is string,
        [(WebhookWorker.Category, "ThrownType")] = value => value is string,
        [(PushHintWorker.Category, "ThrownType")] = value => value is string,
        [(UnreadableKeyLog.Category, "ThrownType")] = value => value is string,

        [(ServerKeyedAccountCount.Category, "ThrownType")] = value => value is string,

        // A number of accounts, never which ones.
        [(ServerKeyedAccountCount.Category, "Count")] = value => value is int and >= 0,

        // The id of a stored key whose row cannot be read; the public half of its token, never the secret.
        [(UnreadableKeyLog.Category, "KeyId")] = value => value is Guid,

        // Only the name of a budget setting; never counts, types or identifiers.
        [(UploadBudget.Category, "Budget")] = value => value is string text && UploadBudget.BudgetNames.Contains(text),

        // Only the documented event types or "other"; never the user identifier or an address from the payload.
        [(AppleNotifications.Category, "EventType")] = value => value is string text &&
            (AppleNotifications.KnownTypes.Contains(text) || text == AppleNotifications.OtherType),

        // The configured path of the setup token file, never the token.
        [(SetupTokenIssuer.Category, "TokenFile")] = value => value is string,
        [(CrashReport.Category, "ValidationFailures")] = value => value is string,
        [(LifetimeCategory, "address")] = value => value is string text && IsListenAddress(text),
        [(LifetimeCategory, "EnvName")] = value => value is string,
        [(LifetimeCategory, "envName")] = value => value is string,
    };

    public static bool IsAllowed(string category, string name, [NotNullWhen(true)] object? value)
    {
        return value is not null && Rules.TryGetValue((category, name), out var rule) && rule(value);
    }

    public static bool IsKnownMethod(string method)
    {
        return method is "GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE" or "OPTIONS" or "TRACE" or
            "CONNECT" or RequestLogMiddleware.OtherMethod;
    }

    private static bool IsListenAddress(string text)
    {
        return Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
               uri.UserInfo.Length == 0 && uri.PathAndQuery == "/" && uri.Fragment.Length == 0;
    }
}
