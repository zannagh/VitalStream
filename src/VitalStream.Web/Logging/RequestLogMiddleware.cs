// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using VitalStream.Web.Hosting;

namespace VitalStream.Web.Logging;

/// <summary>
/// One line per request: method, route template, status and duration. Never the path, query, headers or body, and
/// nothing about the caller. Health probes are logged at Debug, so they show only when asked for.
/// </summary>
public sealed partial class RequestLogMiddleware(RequestDelegate next, ILogger<RequestLogMiddleware> logger)
{
    public const string Category = "VitalStream.Web.Logging.RequestLogMiddleware";

    public const string OtherMethod = "OTHER";

    public async Task InvokeAsync(HttpContext context)
    {
        var health = HealthEndpoints.IsHealthPath(context.Request.Path);
        var started = Stopwatch.GetTimestamp();
        await next(context);

        var method = HttpMethods.GetCanonicalizedValue(context.Request.Method);
        var knownMethod = AllowedLogFields.IsKnownMethod(method) ? method : OtherMethod;
        var template = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
        var status = context.Response.StatusCode;
        var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (health)
        {
            LogProbe(knownMethod, template, status, elapsed);
        }
        else
        {
            LogRequest(knownMethod, template, status, elapsed);
        }
    }

    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "Request {RequestMethod} {RouteTemplate} returned {StatusCode} in {ElapsedMilliseconds} ms")]
    private partial void LogRequest(string requestMethod, string routeTemplate, int statusCode, long elapsedMilliseconds);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Debug,
        Message = "Health probe {RequestMethod} {RouteTemplate} returned {StatusCode} in {ElapsedMilliseconds} ms")]
    private partial void LogProbe(string requestMethod, string routeTemplate, int statusCode, long elapsedMilliseconds);
}
