// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Net.Http.Json;

namespace VitalStream.Web.Tests.Apple;

/// <summary>Off by default: without the setting, none of the Apple endpoints exist and no secret is needed.</summary>
public sealed class AppleDisabledTests
{
    [Theory]
    [InlineData("/auth/apple/start")]
    [InlineData("/auth/apple/link/start")]
    [InlineData("/auth/apple/app/nonce")]
    public async Task Disabled_EndpointsDoNotExist(string path)
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(new { }) };
        request.Headers.Add("Origin", TestHost.PublicOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
