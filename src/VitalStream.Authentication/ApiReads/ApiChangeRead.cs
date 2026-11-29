// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Contracts.Api;

namespace VitalStream.Authentication.ApiReads;

/// <summary>
/// A read of the change feed: the page, or none when the cursor was not issued for this credential, or when it has
/// expired (<see cref="ApiReadLimits.ChangeCursorLifetime"/>) and the client must start again without one.
/// </summary>
public sealed record ApiChangeRead(ApiChangePage? Page, bool CursorExpired)
{
    public override string ToString() => nameof(ApiChangeRead);
}
