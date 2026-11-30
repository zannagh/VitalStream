// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.Concurrent;
using System.Net;

namespace VitalStream.Web.Tests.Push;

/// <summary>Stands in for Apple's gateway under the real sender's HttpClient: records request paths and answers 200.</summary>
internal sealed class RecordingApnsHandler : HttpMessageHandler
{
    private readonly SemaphoreSlim seen = new(0);

    public ConcurrentQueue<string> Paths { get; } = new();

    public Task<bool> NextAsync(TimeSpan timeout) => seen.WaitAsync(timeout);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Paths.Enqueue(request.RequestUri!.AbsolutePath);
        seen.Release();
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}
