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

    /// <summary>Where the phone enrols with a setup code; like <see cref="Enrollment"/>, without a device credential.</summary>
    public const string SetupEnrollment = Version + "/setup/enrol";

    /// <summary>Where a new iPhone enrols as the recovery device with the code of a recovery QR, without a device credential.</summary>
    public const string RecoveryEnrollment = Version + "/recovery/enrol";

    public const string NextSecretHeader = "VitalStream-Next-Secret-Hash";

    /// <summary>The body limit of requests without a larger one of their own.</summary>
    public const long DefaultBodyLimit = 4 * 1024;

    // A batch carries up to 1 MiB of ciphertext as base64 inside JSON; 500 UUIDs of deletes take about 20 KiB.
    private static readonly Dictionary<string, long> BodyLimits = new(StringComparer.OrdinalIgnoreCase)
    {
        [Version + "/batches"] = 2 * 1024 * 1024,
        [Version + "/deletes"] = 64 * 1024,

        // Up to 17 manifests of at most about 14 KiB each (256 grants), as base64 inside JSON.
        [Version + "/phone-manifest"] = 512 * 1024,

        // A change 2 and up to 1,024 key seals of about 240 bytes each as base64 inside JSON.
        [Version + "/phone-move/complete"] = 384 * 1024,
        [Version + "/recovery"] = 384 * 1024,
        [Version + "/setup/complete"] = 384 * 1024,
        [Version + "/phone-manifest/kit"] = 384 * 1024,
        [Version + "/handoff"] = 96 * 1024,
        [Version + "/handoff/change"] = 384 * 1024,
    };

    private static readonly string[] RecoveryReads =
        [Version + "/phone-manifest", Version + "/phone-manifest/chain", Version + "/recovery", Version + "/notices", Version + "/handoff"];

    private static readonly string[] SetupPhoneReads = [Version + "/phone-manifest", Version + "/notices"];

    // Named one by one, so an endpoint added under setup later is not open to the setup phone by accident.
    private static readonly string[] SetupPhoneWrites = [Version + "/setup/complete"];

    public static bool IsSync(PathString path) => path.StartsWithSegments(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>A path that cancels a pending reset or account deletion (with <c>DELETE</c>), ignoring case like routing.</summary>
    public static bool IsCancel(PathString path) =>
        string.Equals(path.Value?.TrimEnd('/'), Version + "/reset", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path.Value?.TrimEnd('/'), Version + "/deletion", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// What a recovery device may do: read the manifest, its chain, the recovery seal, notices and keys handed to it, ask
    /// for or cancel the recovery, and send the change that makes it the phone when the pinned phone handed it the keys.
    /// </summary>
    public static bool IsRecoveryAllowed(HttpRequest request) =>
        request.Path.Value?.TrimEnd('/') is { } path
        && (HttpMethods.IsGet(request.Method) ? RecoveryReads.Contains(path, StringComparer.OrdinalIgnoreCase)
            : ((HttpMethods.IsPost(request.Method) || HttpMethods.IsDelete(request.Method))
                && string.Equals(path, Version + "/recovery", StringComparison.OrdinalIgnoreCase))
            || (HttpMethods.IsPost(request.Method) && string.Equals(path, Version + "/handoff/change", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// What the phone that enrolled with a setup code may do until its first manifest is stored: finish the setup
    /// (<c>POST /sync/v1/setup/complete</c>), and read the phone manifest (its signed "no manifest") and notices.
    /// </summary>
    public static bool IsSetupPhoneAllowed(HttpRequest request) =>
        request.Path.Value?.TrimEnd('/') is { } path
        && ((HttpMethods.IsPost(request.Method) && SetupPhoneWrites.Contains(path, StringComparer.OrdinalIgnoreCase))
            || (HttpMethods.IsGet(request.Method) && SetupPhoneReads.Contains(path, StringComparer.OrdinalIgnoreCase)));

    public static bool IsEnrollment(HttpRequest request) =>
        HttpMethods.IsPost(request.Method) && request.Path.Value?.TrimEnd('/') is { } path
        && (string.Equals(path, Enrollment, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, SetupEnrollment, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, RecoveryEnrollment, StringComparison.OrdinalIgnoreCase));

    public static long BodyLimit(HttpRequest request) =>
        request.Path.Value is { } path && BodyLimits.TryGetValue(path.TrimEnd('/'), out var limit) ? limit : DefaultBodyLimit;
}
