// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VitalStream.Web.Logging;

namespace VitalStream.Web.Tests;

/// <summary>Collects everything the host writes through its log provider.</summary>
internal sealed class LogCapture
{
    private readonly StringWriter buffer = new();

    private readonly TextWriter writer;

    public LogCapture()
    {
        writer = TextWriter.Synchronized(buffer);
    }

    public string Text
    {
        get
        {
            lock (writer)
            {
                return buffer.ToString();
            }
        }
    }

    public void Register(IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton(new LogOutput(writer)));
    }
}
