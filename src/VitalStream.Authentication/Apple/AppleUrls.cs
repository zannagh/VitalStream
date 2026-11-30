// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>Apple's endpoints, as its OpenID configuration at <c>https://appleid.apple.com/.well-known/openid-configuration</c> names them.</summary>
public static class AppleUrls
{
    /// <summary>The named <see cref="System.Net.Http.HttpClient"/> for every call to Apple.</summary>
    public const string HttpClientName = "apple";

    public const string Issuer = "https://appleid.apple.com";

    public const string Authorize = "https://appleid.apple.com/auth/authorize";

    public const string Token = "https://appleid.apple.com/auth/token";

    public const string Keys = "https://appleid.apple.com/auth/keys";

    public const string Revoke = "https://appleid.apple.com/auth/revoke";

    /// <summary>The path Apple posts the authorization to; with the public origin, the registered return URL.</summary>
    public const string CallbackPath = "/auth/apple/callback";

    /// <summary>The path Apple posts server-to-server notifications to.</summary>
    public const string NotificationsPath = "/auth/apple/notifications";
}
