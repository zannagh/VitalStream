// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>What the owner asks for; nothing is preselected, and without <see cref="ExpiresInDays"/> it does not expire.</summary>
public sealed record WebhookRequest(string? Name, string? Url, IReadOnlyList<string?>? Groups, int? ExpiresInDays = null)
{
    public override string ToString() => nameof(WebhookRequest);
}
