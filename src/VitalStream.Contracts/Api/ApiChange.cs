// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Contracts.Api;

/// <summary>One change: a sample stored, restored or deleted. <c>sample</c> is set unless it was deleted.</summary>
public sealed record ApiChange(Guid Uuid, string Type, string Group, bool Deleted, ApiSample? Sample)
{
    public override string ToString() => nameof(ApiChange);
}
