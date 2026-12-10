// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.OpenApi;
using VitalStream.Web.Identity;

namespace VitalStream.Web.Api;

/// <summary>
/// The OpenAPI document of <c>/api/v1</c> and the anonymous <c>/auth/instance</c>, generated from the endpoints. It is
/// not served: it is checked into the repository (<see cref="RepositoryPath"/>), a test fails when it no longer matches
/// the endpoints, and CI compares it with the target branch's copy to catch breaking changes.
/// </summary>
public static class ApiDocument
{
    public const string Name = "v1";

    public const string RepositoryPath = "docs/openapi/v1.json";

    /// <summary>OpenAPI 3.0, which the breaking-change check in CI reads fully.</summary>
    public const OpenApiSpecVersion SpecVersion = OpenApiSpecVersion.OpenApi3_0;

    public static IServiceCollection AddVitalStreamApiDocument(this IServiceCollection services) =>
        services.AddOpenApi(Name, options =>
        {
            options.OpenApiVersion = SpecVersion;
            options.ShouldInclude = description => description.RelativePath is { } path &&
                (path.StartsWith("api/v1/", StringComparison.Ordinal) || path == InstanceEndpoints.RelativePath);
            options.AddDocumentTransformer<ApiDocumentTransformer>();
        });
}
