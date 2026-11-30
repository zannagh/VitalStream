// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using VitalStream.Authentication.Push;

namespace VitalStream.Web.Tests.Push;

/// <summary>A synthetic APNs key and ids, made for each test run; nothing Apple issued.</summary>
internal static class PushSecrets
{
    public const string KeyId = "SYNTHKEY01";

    public const string TeamId = "SYNTHTEAM1";

    public const string Topic = "org.example.synthetic";

    public static readonly ECDsa Key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public static readonly string KeyPem = Key.ExportPkcs8PrivateKeyPem();

    public static (string Key, string Value)[] Settings(bool sandbox = false) =>
    [
        ("VitalStream:Apns:Enabled", "true"),
        ("VitalStream:Apns:UseSandbox", sandbox ? "true" : "false"),
        (ApnsSecrets.PrivateKeyName, KeyPem),
        (ApnsSecrets.KeyIdName, KeyId),
        (ApnsSecrets.TeamIdName, TeamId),
        (ApnsSecrets.TopicName, Topic),
    ];

    public static ApnsSecrets Secrets() => new() { PrivateKey = KeyPem, KeyId = KeyId, TeamId = TeamId, Topic = Topic };
}
