// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Data.Common;

namespace VitalStream.Web.Logging;

/// <summary>
/// Errors the data layer logs only because a caller cancelled: a command Postgres stopped on request (SQLSTATE 57014)
/// or an <see cref="OperationCanceledException"/>, alone or inside another exception. EF logs the transaction behind
/// such a command as failed (event 20205); that line says nothing the cancellation's own log line does not.
/// </summary>
public static class CancellationLog
{
    public const string DataCategoryPrefix = "Microsoft.EntityFrameworkCore";

    private const string QueryCanceled = "57014";

    /// <summary>Whether a data-layer warning or error with <paramref name="exception"/> is left out of the log.</summary>
    public static bool IsDroppedDataError(string category, LogLevel level, Exception? exception) =>
        level >= LogLevel.Warning && category.StartsWith(DataCategoryPrefix, StringComparison.Ordinal) && IsCancellation(exception);

    public static bool IsCancellation(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException || current is DbException { SqlState: QueryCanceled })
            {
                return true;
            }
        }

        return false;
    }
}
