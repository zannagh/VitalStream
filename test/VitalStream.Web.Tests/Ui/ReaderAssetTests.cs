// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Web.Reader;

namespace VitalStream.Web.Tests.Ui;

/// <summary>The built browser reader: served under its content name for good, with the integrity the script tag carries.</summary>
public sealed class ReaderAssetTests
{
    [Fact]
    public async Task ReaderFiles_AreServedImmutable_AndMatchTheirIntegrity()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();
        var assets = factory.Services.GetRequiredService<ReaderAssets>();

        foreach (var asset in new[] { assets.Reader, assets.Worker })
        {
            using var response = await client.GetAsync(new Uri(asset.Path, UriKind.Relative));
            var bytes = await response.Content.ReadAsByteArrayAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
            Assert.Equal("sha384-" + Convert.ToBase64String(SHA384.HashData(bytes)), asset.Integrity);
            Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task OtherFiles_KeepTheirCaching()
    {
        await using var factory = TestHost.Create();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/js/lock.js", UriKind.Relative));

        Assert.NotEqual("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        Assert.False(ReaderAssets.IsImmutable("/reader/reader-assets.json"));
        Assert.False(ReaderAssets.IsImmutable("/readers/x.js"));
    }
}
