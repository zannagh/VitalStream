// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace VitalStream.Web.Api;

/// <summary>Names the document and declares the bearer credential every <c>/api/v1</c> operation needs.</summary>
public sealed class ApiDocumentTransformer : IOpenApiDocumentTransformer
{
    private const string Scheme = "bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Info = new OpenApiInfo
        {
            Title = "VitalStream API",
            Version = "v1",
            Description = "Read access to health samples for an API credential `vs_<id>_<secret>`. Records come sealed, with keys that only the private key of the credential's public key opens. The paths under `/api/v1/webhooks` manage webhooks and take a management key `vsm_<id>_<secret>` instead, and seal group keys on the client; neither key works for the other. Times are microseconds since the Unix epoch, UTC. `/auth/instance` takes no credential.",
        };
        document.Servers = [];
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
        {
            [Scheme] = new OpenApiSecurityScheme { Type = SecuritySchemeType.Http, Scheme = Scheme },
        };
        document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(Scheme, document)] = [] }];
        return Task.CompletedTask;
    }
}
