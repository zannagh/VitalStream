// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// The phone's API. It authenticates with a bearer device credential only: requests under <see cref="Prefix"/> skip the
/// Origin check and the session middleware, so a cookie sent along is ignored and cannot act for anyone. Without a
/// cookie a cross-site page has no ambient authority here, and it cannot read or set the Authorization header.
/// </summary>
public static class SyncPaths
{
    public const string Prefix = "/sync";

    public const string NextSecretHeader = "VitalStream-Next-Secret-Hash";

    public static bool IsSync(PathString path) => path.StartsWithSegments(Prefix, StringComparison.Ordinal);
}
