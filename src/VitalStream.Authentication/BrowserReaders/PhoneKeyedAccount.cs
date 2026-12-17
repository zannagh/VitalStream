// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Sessions;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Authentication.BrowserReaders;

/// <summary>
/// Whether the signed-in account's phone holds its keys (phone authority, which every account has; a row with anything
/// else fails to read): the one rule every page and endpoint uses for it. Scoped, so the layout and the page of one
/// request share one query.
/// </summary>
public sealed class PhoneKeyedAccount(BoundContextFactory contexts, RequestUser user)
{
    /// <summary>The rule itself, for queries that check it on their own context.</summary>
    public static readonly Expression<Func<User, bool>> Rule = u => u.KeyAuthority == KeyAuthority.Phone;

    private Task<bool>? answer;

    /// <summary>False without a signed-in account.</summary>
    public Task<bool> IsAsync(CancellationToken cancellationToken = default) => answer ??= ReadAsync(cancellationToken);

    public override string ToString() => nameof(PhoneKeyedAccount);

    private async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId)
        {
            return false;
        }

        await using var context = contexts.For(userId);
        return await context.Users.AnyAsync(Rule, cancellationToken);
    }
}
