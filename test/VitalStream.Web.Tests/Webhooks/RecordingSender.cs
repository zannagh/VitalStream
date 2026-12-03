// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Webhooks;

namespace VitalStream.Web.Tests.Webhooks;

/// <summary>Takes the place of the network: keeps every message and answers as told.</summary>
internal sealed class RecordingSender : IWebhookSender
{
    public List<WebhookMessage> Messages { get; } = [];

    public WebhookSendResult Answer { get; set; } = WebhookSendResult.FromStatus(200);

    /// <summary>Gets or sets something to wait for inside each attempt.</summary>
    public Func<Task>? Meanwhile { get; set; }

    public async Task<WebhookSendResult> SendAsync(WebhookMessage message, CancellationToken cancellationToken)
    {
        lock (Messages)
        {
            Messages.Add(message);
        }

        if (Meanwhile is { } wait)
        {
            await wait();
        }

        return Answer;
    }
}
