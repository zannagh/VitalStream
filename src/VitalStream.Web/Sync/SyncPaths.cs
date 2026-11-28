// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The phone's API. It authenticates with a bearer device credential only: requests under <see cref="Prefix"/> skip the
/// Origin check and the session middleware, so a cookie sent along is ignored and cannot act for anyone. Without a
/// cookie a cross-site page has no ambient authority here, and it cannot read or set the Authorization header. Paths
/// are matched ignoring case, as routing does, so <c>/SYNC</c> cannot reach a sync endpoint with the session attached.
/// </summary>
public static class SyncPaths
{
    public const string Prefix = "/sync";

    public const string Version = Prefix + "/v1";

    public const string Enrollment = Version + "/devices";

    public const string NextSecretHeader = "VitalStream-Next-Secret-Hash";

    /// <summary>The body limit of requests without a larger one of their own.</summary>
    public const long DefaultBodyLimit = 4 * 1024;

    private static readonly Dictionary<string, long> BodyLimits = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsSync(PathString path) => path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase);

    public static bool IsEnrollment(HttpRequest request) =>
        HttpMethods.IsPost(request.Method) && string.Equals(request.Path.Value?.TrimEnd('/'), Enrollment, StringComparison.OrdinalIgnoreCase);

    public static long BodyLimit(HttpRequest request) =>
        request.Path.Value is { } path && BodyLimits.TryGetValue(path.TrimEnd('/'), out var limit) ? limit : DefaultBodyLimit;
}
