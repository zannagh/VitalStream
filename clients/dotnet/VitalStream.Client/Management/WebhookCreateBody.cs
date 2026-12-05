// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json.Serialization;

namespace VitalStream.Client.Management;

/// <summary>The body of <c>POST /api/v1/webhooks</c>.</summary>
internal sealed record WebhookCreateBody(
    string Name,
    string Url,
    string PublicKey,
    IReadOnlyList<string> Groups,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? ExpiresInDays,
    Guid CredentialId,
    IReadOnlyList<AgentWrap> Wraps,
    IReadOnlyList<string>? LocationEvents,
    int? CollectMinutes);
