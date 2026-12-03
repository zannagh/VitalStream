// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>How an attempt went: the answer's status, or a fixed word for why there is none.</summary>
public sealed record WebhookSendResult(int? HttpStatus, string? Failure)
{
    public const string Timeout = "timeout";

    public const string Address = "address";

    public const string Connection = "connection";

    public const string Redirect = "redirect";

    public const string Status = "status";

    public const string Cancelled = "cancelled";

    public bool Succeeded => Failure is null;

    public static WebhookSendResult FromStatus(int status)
    {
        var failure = status switch
        {
            >= 200 and <= 299 => null,
            >= 300 and <= 399 => Redirect,
            _ => Status,
        };
        return new WebhookSendResult(status, failure);
    }
}
