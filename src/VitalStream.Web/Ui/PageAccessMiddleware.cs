// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.Components.Endpoints;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Ui;

/// <summary>
/// Sends a request for a page without a session to the sign-in page, before anything of the page runs: no rendering and
/// no form handler. Closed by default: only a page marked <see cref="PublicPageAttribute"/> is open.
/// </summary>
public sealed class PageAccessMiddleware(RequestDelegate next)
{
    public const string SignInPath = "/signin";

    public Task InvokeAsync(HttpContext context, RequestUser user)
    {
        var page = context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>()?.Type;
        if (page is null || user.UserId is not null || page.IsDefined(typeof(PublicPageAttribute), inherit: false))
        {
            return next(context);
        }

        context.Response.Redirect(SignInPath);
        return Task.CompletedTask;
    }
}
