// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Apple;

/// <summary>An <see cref="IHttpClientFactory"/> whose clients all talk to a <see cref="FakeApple"/>, for tests without a host.</summary>
internal sealed class FakeAppleClients(FakeApple apple) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(apple.Handler(), disposeHandler: true);
}
