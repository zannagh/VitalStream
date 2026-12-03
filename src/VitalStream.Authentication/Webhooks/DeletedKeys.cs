// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Webhooks;

/// <summary>The keys of a webhook being deleted.</summary>
/// <param name="Keys">The ids of every key found.</param>
/// <param name="IsKnown">Whether an authentic row names the webhook.</param>
internal sealed record DeletedKeys(IReadOnlyList<Guid> Keys, bool IsKnown);
