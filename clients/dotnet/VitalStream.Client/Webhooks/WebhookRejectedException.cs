// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Webhooks;

/// <summary>A webhook request that must not be trusted. Answer it with 401 or 400 and do no work.</summary>
public sealed class WebhookRejectedException : Exception
{
    public WebhookRejectedException()
    {
    }

    public WebhookRejectedException(string message)
        : base(message)
    {
    }

    public WebhookRejectedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public WebhookRejectedException(WebhookRejection reason, string message)
        : base(message)
    {
        Reason = reason;
    }

    public WebhookRejectedException(WebhookRejection reason, string message, Exception innerException)
        : base(message, innerException)
    {
        Reason = reason;
    }

    /// <summary>Gets why it was refused.</summary>
    public WebhookRejection Reason { get; }
}
