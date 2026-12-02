// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Webhooks;

/// <summary>What the owner asks for; nothing is preselected.</summary>
public sealed record WebhookRequest(string? Name, string? Url, IReadOnlyList<string?>? Groups)
{
    public override string ToString() => nameof(WebhookRequest);
}
