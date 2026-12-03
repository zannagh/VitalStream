// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Api;

/// <summary>
/// The REST API for consumers. Like the phone's sync API it authenticates with a bearer credential only: requests
/// under <see cref="Prefix"/> skip the Origin check and the session middleware, so a cookie sent along is ignored and
/// cannot act for anyone, and a cross-site page can neither read nor set the Authorization header. Paths are matched
/// ignoring case, as routing does, so <c>/API</c> cannot reach an API endpoint with the session attached.
/// </summary>
public static class ApiPaths
{
    public const string Prefix = "/api";

    public const string Version = Prefix + "/v1";

    /// <summary>The body limit of every API request until an endpoint takes larger bodies.</summary>
    public const long BodyLimit = 64 * 1024;

    /// <summary>The webhook management API; only management keys are accepted below it, and nowhere else.</summary>
    public const string Webhooks = Version + "/webhooks";

    public static bool IsManagement(PathString path) => path.StartsWithSegments(Webhooks, StringComparison.OrdinalIgnoreCase);

    public static bool IsApi(PathString path) => path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase);
}
