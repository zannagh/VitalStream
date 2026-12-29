// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.DataProtection;
using VitalStream.Authentication.Accounts;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Sessions;

namespace VitalStream.Web.Ui;

/// <summary>
/// Makes a browser delete its reader once the account is deleted. The deletion is carried out days after it was asked
/// for, when the session is long gone, and a page without a session looks the same after an idle hour. So a browser that
/// opens a page while the deletion is pending gets the account's id in a sealed cookie; its first page after the
/// deletion carries <see cref="ReaderForgetSignal"/>, and a cancelled deletion only removes the cookie.
/// </summary>
public sealed class ReaderDeletionMiddleware(RequestDelegate next, IDataProtectionProvider protection)
{
    public const string CookieName = "__Host-vs_reader_deletion";

    /// <summary>As long as browsers keep a cookie: the browser may come back late.</summary>
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(400);

    private readonly IDataProtector protector = protection.CreateProtector("VitalStream.ReaderDeletion");

    public Task InvokeAsync(HttpContext context, RequestUser user, AccountDeletion deletion, ManifestAnchors anchors)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(user);
        if (context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null)
        {
            Mark(context, user.UserId, deletion, anchors);
        }

        return next(context);
    }

    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        IsEssential = true,
        MaxAge = maxAge,
    };

    private void Mark(HttpContext context, Guid? userId, AccountDeletion deletion, ManifestAnchors anchors)
    {
        Guid? marked = null;
        if (context.Request.Cookies.TryGetValue(CookieName, out var value))
        {
            marked = Read(value);
            var deleted = marked is { } account && anchors.IsDeleted(account);
            if (deleted)
            {
                ReaderForgetSignal.Write(context.Response);
            }

            if (deleted || marked is not { } waiting || deletion.Due(waiting) is null)
            {
                context.Response.Cookies.Delete(CookieName, Options(null));
                marked = null;
            }
        }

        if (userId is { } current && marked is null && deletion.Due(current) is not null)
        {
            context.Response.Cookies.Append(CookieName, protector.Protect(current.ToString("N")), Options(Lifetime));
        }
    }

    private Guid? Read(string value)
    {
        try
        {
            return Guid.TryParse(protector.Unprotect(value), out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
