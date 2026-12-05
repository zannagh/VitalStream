// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Records;

namespace VitalStream.Client.Webhooks;

/// <summary>A webhook request whose signature checked out, with its records opened.</summary>
/// <param name="Message">The message as it arrived.</param>
/// <param name="Records">The opened records, in order; empty for a ping or a resync.</param>
/// <param name="IsRepeat">The message was already finished: answer 200 and do not do the work again.</param>
public sealed record ReceivedWebhook(WebhookMessage Message, IReadOnlyList<OpenedRecord> Records, bool IsRepeat);
