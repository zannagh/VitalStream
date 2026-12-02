// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>The groups a webhook should have from now on.</summary>
public sealed record ApiWebhookGroups(IReadOnlyList<string?>? Groups);
