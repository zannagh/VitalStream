// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using VitalStream.Core.Data;
using VitalStream.Web.Configuration;

namespace VitalStream.Web.Identity;

/// <summary>
/// <c>GET /auth/instance</c>: anonymous, so that the app can say how to get an account on a server before anyone has
/// one there. It tells no more than the sign-in page does, apart from whether the instance has an owner.
/// </summary>
public static class InstanceEndpoints
{
    public const string RelativePath = "auth/instance";

    public const string SourceUrl = "https://github.com/zannagh/VitalStream";

    /// <summary>The oldest app version that works with this server. Raised when an older app would stop working.</summary>
    public const string MinimumAppVersion = "0.1.0";

    private const int FormatVersion = 1;

    private const string CacheControl = "max-age=300";

    public static void MapInstance(this RouteGroupBuilder auth)
    {
        auth.MapGet("/instance", GetAsync)
            .WithTags("Instance")
            .WithSummary("What this server offers before sign-in. Takes no credential.")
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                // The document requires the bearer credential everywhere else.
                operation.Security = [new OpenApiSecurityRequirement()];
                return Task.CompletedTask;
            });
    }

    private static async Task<Ok<InstanceView>> GetAsync(
        HttpContext http,
        IOptions<SignUpOptions> signUp,
        BoundContextFactory contexts,
        CancellationToken cancellationToken)
    {
        // Across users on purpose: a caller without a session has none of its own, and only "is there an owner" leaves.
        await using var context = contexts.For(null);
        var claimed = await context.Users.IgnoreQueryFilters().AnyAsync(u => u.IsOwner, cancellationToken);

        http.Response.Headers.CacheControl = CacheControl;
        return TypedResults.Ok(new InstanceView(FormatVersion, signUp.Value.Mode, !claimed, SourceUrl, MinimumAppVersion));
    }
}
