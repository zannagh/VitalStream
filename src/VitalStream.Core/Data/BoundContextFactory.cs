// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;

namespace VitalStream.Core.Data;

/// <summary>
/// Creates contexts bound to an explicit account rather than to the signed-in one. Sign-in code needs this: it writes rows
/// of an account that is not signed in yet (a new owner, or the account a passkey just proved). Everything else uses the
/// context factory, which follows <see cref="ICurrentUser"/>.
/// </summary>
public sealed class BoundContextFactory(DbContextOptions<VitalStreamDbContext> options)
{
    /// <summary>A new context bound to <paramref name="userId"/> (null: nobody, which sees no user-owned row).</summary>
    public VitalStreamDbContext For(Guid? userId) => new(options, new FixedUser(userId));

    private sealed record FixedUser(Guid? UserId) : ICurrentUser;
}
