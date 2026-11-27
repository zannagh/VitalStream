// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Logging;

/// <summary>
/// One line per request: method, route template, status and duration. Never the path, query, headers or body.
/// Health probes are not logged.
/// </summary>
public sealed partial class RequestLogMiddleware(RequestDelegate next, ILogger<RequestLogMiddleware> logger)
{
    public const string Category = "VitalStream.Web.Logging.RequestLogMiddleware";

    public const string OtherMethod = "OTHER";

    public async Task InvokeAsync(HttpContext context)
    {
        if (HealthEndpoints.IsHealthPath(context.Request.Path))
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        await next(context);

        var method = HttpMethods.GetCanonicalizedValue(context.Request.Method);
        LogRequest(
            AllowedLogFields.IsKnownMethod(method) ? method : OtherMethod,
            (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)",
            context.Response.StatusCode,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Request {RequestMethod} {RouteTemplate} returned {StatusCode} in {ElapsedMilliseconds} ms")]
    private partial void LogRequest(string requestMethod, string routeTemplate, int statusCode, long elapsedMilliseconds);
}
