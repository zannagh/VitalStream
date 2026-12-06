// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>A new request's id and end, when <see cref="Outcome"/> is <see cref="BrowserRequestOutcome.Created"/>.</summary>
public sealed record BrowserRequestResult(BrowserRequestOutcome Outcome, Guid RequestId = default, DateTimeOffset ExpiresAt = default)
{
    public override string ToString() => nameof(BrowserRequestResult);
}
