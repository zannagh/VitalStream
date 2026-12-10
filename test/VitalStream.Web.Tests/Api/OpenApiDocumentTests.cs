// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using VitalStream.Web.Api;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// The checked-in OpenAPI document matches the endpoints. After an intended API change, run the tests once with
/// <c>VITALSTREAM_WRITE_OPENAPI=1</c> to rewrite it, and commit the result; CI compares it with the target branch.
/// </summary>
public sealed class OpenApiDocumentTests
{
    private const string RewriteVar = "VITALSTREAM_WRITE_OPENAPI";

    [Fact]
    public async Task CheckedInDocument_MatchesTheEndpoints()
    {
        var generated = await GenerateAsync();
        var path = Path.Combine(RepositoryRoot(), ApiDocument.RepositoryPath);
        if (Environment.GetEnvironmentVariable(RewriteVar) == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, generated);
        }

        Assert.True(File.Exists(path), $"{ApiDocument.RepositoryPath} is missing; run the tests with {RewriteVar}=1.");
        Assert.Equal(generated, (await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Document_HasReadsAndTheWriteQueue_AndRequiresTheBearerCredential()
    {
        var generated = await GenerateAsync();

        Assert.Contains("\"/api/v1/samples\"", generated, StringComparison.Ordinal);
        Assert.Contains("\"/api/v1/changes\"", generated, StringComparison.Ordinal);
        Assert.Contains("\"/api/v1/writes\"", generated, StringComparison.Ordinal);
        Assert.Contains("\"bearer\"", generated, StringComparison.Ordinal);

        // One write and one delete of data; the others are the webhook management API.
        Assert.Equal(1 + 6, Count(generated, "\"post\""));
        Assert.Equal(1 + 1, Count(generated, "\"delete\""));
        Assert.Contains("\"/api/v1/webhooks/keys\"", generated, StringComparison.Ordinal);
        foreach (var verb in new[] { "\"put\"", "\"patch\"" })
        {
            Assert.DoesNotContain(verb, generated, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("/account/", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("/sync/", generated, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Document_ListsTheInstanceInfo_AsTheOnlyPathWithoutACredential()
    {
        using var document = JsonDocument.Parse(await GenerateAsync());
        var paths = document.RootElement.GetProperty("paths").EnumerateObject().ToList();

        var open = paths.Where(p => p.Value.EnumerateObject().Any(o => o.Value.TryGetProperty("security", out _)));

        Assert.Equal("/auth/instance", Assert.Single(open).Name);
        Assert.All(paths, p => Assert.True(p.Name == "/auth/instance" || p.Name.StartsWith("/api/v1/", StringComparison.Ordinal)));
    }

    private static int Count(string text, string part) => (text.Length - text.Replace(part, string.Empty, StringComparison.Ordinal).Length) / part.Length;

    private static async Task<string> GenerateAsync()
    {
        await using var factory = TestHost.Create();
        await using var scope = factory.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>(ApiDocument.Name);
        var document = await provider.GetOpenApiDocumentAsync();
        await using var stream = new MemoryStream();
        await document.SerializeAsJsonAsync(stream, ApiDocument.SpecVersion);
        return Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n") + "\n";
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "VitalStream.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
