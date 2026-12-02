// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using VitalStream.Web.Logging;
using VitalStream.Web.Tests.Apple;

namespace VitalStream.Web.Tests;

/// <summary>A request the client gave up on is logged as a cancellation, not as a server error.</summary>
public sealed class CancelledRequestTests
{
    [Fact]
    public async Task ACancelledRequest_Gets499_AndIsLoggedAsACancellation()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };
        var logger = new ListLogger<ExceptionBoundaryMiddleware>();
        var boundary = new ExceptionBoundaryMiddleware(
            _ => throw new InvalidOperationException("synthetic", new OperationCanceledException()),
            logger);

        await boundary.InvokeAsync(context);

        Assert.Equal(ExceptionBoundaryMiddleware.ClientClosedRequest, context.Response.StatusCode);
        Assert.Equal(["The client cancelled the request"], logger.Messages);
    }

    [Fact]
    public async Task AFailureAfterTheClientLeft_IsStillA500()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };
        var logger = new ListLogger<ExceptionBoundaryMiddleware>();
        var boundary = new ExceptionBoundaryMiddleware(_ => throw new InvalidOperationException("synthetic"), logger);

        await boundary.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal(["Unhandled exception while handling a request"], logger.Messages);
    }

    [Fact]
    public async Task AFailureWhileTheClientWaits_IsStillA500()
    {
        var context = new DefaultHttpContext();
        var logger = new ListLogger<ExceptionBoundaryMiddleware>();
        var boundary = new ExceptionBoundaryMiddleware(_ => throw new OperationCanceledException(), logger);

        await boundary.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal(["Unhandled exception while handling a request"], logger.Messages);
    }

    [Fact]
    public void DataLayerErrors_ThatOnlyReportACancellation_AreLeftOut()
    {
        var lines = new List<string>();
        var data = new AllowListLogger("Microsoft.EntityFrameworkCore.Database.Transaction", lines.Add);
        var ours = new AllowListLogger("VitalStream.Test", lines.Add);
        var cancelled = new InvalidOperationException("synthetic", new OperationCanceledException());

        data.Log(LogLevel.Error, new EventId(20205), (object?)null, cancelled, (_, _) => string.Empty);
        data.Log(LogLevel.Error, new EventId(20205), (object?)null, new InvalidOperationException("synthetic"), (_, _) => string.Empty);
        ours.Log(LogLevel.Error, new EventId(3), (object?)null, cancelled, (_, _) => string.Empty);

        Assert.Equal(2, lines.Count);
        Assert.Contains("\"eventId\":20205", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"eventId\":3", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void ACommandPostgresStoppedOnRequest_IsACancellation()
    {
        Assert.True(CancellationLog.IsCancellation(new Npgsql.PostgresException("synthetic", "ERROR", "ERROR", "57014")));
        Assert.False(CancellationLog.IsCancellation(new Npgsql.PostgresException("synthetic", "ERROR", "ERROR", "23505")));
        Assert.False(CancellationLog.IsCancellation(null));
    }
}
