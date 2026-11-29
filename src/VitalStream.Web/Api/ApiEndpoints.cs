// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Credentials;

namespace VitalStream.Web.Api;

/// <summary>
/// <c>/api/v1</c>. Every request is authenticated by <see cref="ApiAuthMiddleware"/> before it gets here. For now only
/// <c>GET me</c>, which lets client packages check a credential; data endpoints follow. Credential management is not
/// reachable from here: it needs a web session.
/// </summary>
public static class ApiEndpoints
{
    public static void MapVitalStreamApiEndpoints(this WebApplication app)
    {
        var api = app.MapGroup(ApiPaths.Version);
        api.MapGet("/me", MeAsync);
    }

    private static async Task<IResult> MeAsync(ApiCaller caller, CredentialKeyring keyring, CancellationToken cancellationToken)
    {
        var credential = caller.Credential;
        var readable = await keyring.ReadableGroupsAsync(credential, caller.Secret, cancellationToken);
        return Results.Ok(new WhoAmIView(credential.Id, credential.Name, credential.Scopes, readable, credential.ExpiresAt));
    }
}
