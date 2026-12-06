// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data.Common;

namespace VitalStream.Authentication.Accounts;

/// <summary>Postgres errors the services answer themselves instead of failing the request.</summary>
public static class PostgresErrors
{
    /// <summary>A lock was not granted within <c>lock_timeout</c>.</summary>
    public const string LockNotAvailable = "55P03";

    /// <summary>A statement ran into <c>statement_timeout</c> (or was cancelled).</summary>
    public const string QueryCanceled = "57014";

    /// <summary>A unique constraint or primary key refused a row.</summary>
    public const string UniqueViolation = "23505";

    /// <summary>Whether <paramref name="exception"/> or one inside it is a Postgres error with <paramref name="sqlState"/>.</summary>
    public static bool Is(Exception? exception, string sqlState)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: { } state } && state == sqlState)
            {
                return true;
            }
        }

        return false;
    }
}
