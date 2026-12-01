// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Logging;

/// <summary>
/// Turns every unhandled exception into a status code with an empty body. It runs inside the framework's developer
/// exception page, so that page never sees an exception and cannot echo it, whatever the environment. A request the
/// client gave up on is no server error: whatever it threw on the way out (a cancelled database command, the aborted
/// transaction behind it) is logged as a cancellation and answered with 499, which no client ever reads.
/// </summary>
public sealed partial class ExceptionBoundaryMiddleware(
    RequestDelegate next,
    ILogger<ExceptionBoundaryMiddleware> logger)
{
    /// <summary>The status nginx made common for a request its client closed; never sent, since nobody is listening.</summary>
    public const int ClientClosedRequest = 499;

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException exception)
        {
            LogBadRequest(exception);
            Respond(context, exception.StatusCode);
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            LogCancelled();
            Respond(context, ClientClosedRequest);
        }
        catch (Exception exception)
        {
            LogUnhandled(exception);
            Respond(context, StatusCodes.Status500InternalServerError);
        }
    }

    private static void Respond(HttpContext context, int statusCode)
    {
        if (context.Response.HasStarted)
        {
            // The status is already sent; cutting the connection tells the client the response is incomplete.
            context.Abort();
            return;
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
    }

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "The request was malformed or too large")]
    private partial void LogBadRequest(Exception exception);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "The client cancelled the request")]
    private partial void LogCancelled();

    [LoggerMessage(EventId = 3, Level = LogLevel.Error, Message = "Unhandled exception while handling a request")]
    private partial void LogUnhandled(Exception exception);
}
