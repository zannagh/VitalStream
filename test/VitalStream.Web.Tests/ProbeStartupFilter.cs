// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace VitalStream.Web.Tests;

/// <summary>
/// Adds test-only behaviour behind the whole application pipeline: whatever the host did not handle itself arrives
/// here. Each path pushes the request body into one place that must not reach a log, a span or an error body.
/// </summary>
internal sealed class ProbeStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            next(app);
            app.Use(HandleAsync);
        };
    }

    private static async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        if (!context.Request.Path.StartsWithSegments("/probe"))
        {
            await next(context);
            return;
        }

        using var reader = new StreamReader(context.Request.Body);
        var body = await reader.ReadToEndAsync();
        var loggers = (ILoggerFactory)context.RequestServices.GetService(typeof(ILoggerFactory))!;
        switch (context.Request.Path.Value)
        {
            case "/probe/throw":
                var failure = new InvalidOperationException(body, new FormatException(body));
                failure.Data["value"] = body;
                throw failure;
            case "/probe/bad-request":
                throw new BadHttpRequestException(body, StatusCodes.Status400BadRequest);
            case "/probe/ambient":
                await context.Response.WriteAsync(DescribeAmbientTrace(Activity.Current));
                break;
            case "/probe/log":
                ProbeLogging.WriteEverywhere(loggers, body);
                break;
            case "/probe/trace":
                Activity.Current?.SetTag("db.statement", body);
                Activity.Current?.SetTag("url.query", body);
                Activity.Current?.SetStatus(ActivityStatusCode.Error, body);
                break;
        }
    }

    private static string DescribeAmbientTrace(Activity? activity)
    {
        var baggage = string.Join(',', activity?.Baggage.Select(item => $"{item.Key}={item.Value}") ?? []);
        var telemetry = string.Join(',', OpenTelemetry.Baggage.Current.GetBaggage().Select(i => $"{i.Key}={i.Value}"));
        return $"trace={activity?.TraceId} parent={activity?.ParentId} state={activity?.TraceStateString} " +
               $"{baggage} {telemetry}";
    }
}
