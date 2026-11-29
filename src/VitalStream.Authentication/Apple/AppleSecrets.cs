// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Configuration;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// The Sign in with Apple secrets, read from exactly these environment variables (in Kubernetes, the Secret
/// <c>vitalstream-apple-signin</c> mounted with <c>envFrom</c>). Never logged; refusals name the variable only.
/// </summary>
public sealed class AppleSecrets
{
    public const string PrivateKeyName = "APPLE_SIGNIN_PRIVATE_KEY";

    public const string KeyIdName = "APPLE_SIGNIN_KEY_ID";

    public const string TeamIdName = "APPLE_SIGNIN_TEAM_ID";

    public const string ServicesIdName = "APPLE_SIGNIN_SERVICES_ID";

    /// <summary>Gets or sets the PKCS#8 PEM of the P-256 key Apple issued (the .p8 file's content).</summary>
    public string? PrivateKey { get; set; }

    public string? KeyId { get; set; }

    public string? TeamId { get; set; }

    /// <summary>Gets or sets the Services ID: the web client id and the audience of web identity tokens.</summary>
    public string? ServicesId { get; set; }

    public static void Read(AppleSecrets secrets, IConfiguration configuration)
    {
        secrets.PrivateKey = configuration[PrivateKeyName];
        secrets.KeyId = configuration[KeyIdName];
        secrets.TeamId = configuration[TeamIdName];
        secrets.ServicesId = configuration[ServicesIdName];
    }

    public override string ToString() => nameof(AppleSecrets);
}
