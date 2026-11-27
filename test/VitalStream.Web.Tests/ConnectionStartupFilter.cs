// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace VitalStream.Web.Tests;

/// <summary>The test server has no network connection; this describes one, ahead of the application pipeline.</summary>
internal sealed class ConnectionStartupFilter(string? remoteAddress = null, int localPort = 0) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = remoteAddress is null ? null : IPAddress.Parse(remoteAddress);
                context.Connection.LocalPort = localPort;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}
