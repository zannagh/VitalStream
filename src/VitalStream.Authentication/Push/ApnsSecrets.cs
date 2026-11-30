// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Configuration;

namespace VitalStream.Authentication.Push;

/// <summary>
/// The APNs token key, read from exactly these environment variables (in Kubernetes, the Secret <c>vitalstream-apns</c>
/// mounted with <c>envFrom</c>). Never logged; refusals name the variable only.
/// </summary>
public sealed class ApnsSecrets
{
    public const string PrivateKeyName = "APNS_PRIVATE_KEY";

    public const string KeyIdName = "APNS_KEY_ID";

    public const string TeamIdName = "APNS_TEAM_ID";

    public const string TopicName = "APNS_TOPIC";

    /// <summary>Gets or sets the PKCS#8 PEM of the P-256 key Apple issued for APNs (the .p8 file's content).</summary>
    public string? PrivateKey { get; set; }

    public string? KeyId { get; set; }

    public string? TeamId { get; set; }

    /// <summary>Gets or sets the app's bundle id, the topic every hint is sent to.</summary>
    public string? Topic { get; set; }

    public static void Read(ApnsSecrets secrets, IConfiguration configuration)
    {
        secrets.PrivateKey = configuration[PrivateKeyName];
        secrets.KeyId = configuration[KeyIdName];
        secrets.TeamId = configuration[TeamIdName];
        secrets.Topic = configuration[TopicName];
    }

    public override string ToString() => nameof(ApnsSecrets);
}
