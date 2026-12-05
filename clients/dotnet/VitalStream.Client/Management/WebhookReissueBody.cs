// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Management;

/// <summary>The body of <c>POST /api/v1/webhooks/{id}/rotate</c>.</summary>
internal sealed record WebhookReissueBody(string PublicKey, IReadOnlyList<string> Groups, Guid CredentialId, IReadOnlyList<AgentWrap> Wraps);
