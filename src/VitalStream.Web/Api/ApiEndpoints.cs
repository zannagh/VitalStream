// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>
/// <c>/api/v1</c>. Every request is authenticated by <see cref="ApiAuthMiddleware"/> before it gets here, and
/// <see cref="ApiCallerFilter"/> answers 401 should an endpoint ever be reached without a caller. For now only
/// <c>GET me</c>, which lets client packages check a credential; data endpoints follow. Credential management is not
/// reachable from here: it needs a web session.
/// </summary>
public static class ApiEndpoints
{
    public static void MapVitalStreamApiEndpoints(this WebApplication app)
    {
        var api = app.MapGroup(ApiPaths.Version).AddEndpointFilter<ApiCallerFilter>();
        api.MapGet("/me", Me);
    }

    private static IResult Me(ApiCaller caller)
    {
        var credential = caller.Credential;
        return Results.Ok(new WhoAmIView(credential.Id, credential.Name, credential.Scopes, caller.ReadableGroups, credential.ExpiresAt));
    }
}
