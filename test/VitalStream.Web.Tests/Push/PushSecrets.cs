// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using VitalStream.Authentication.Push;

namespace VitalStream.Web.Tests.Push;

/// <summary>
/// A synthetic APNs key and ids, made for each test run; nothing Apple issued. The host reads the real ones from the
/// process environment only, which tests must not change (they run in parallel), so tests put these in place of what
/// the environment gave.
/// </summary>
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
    ];

    /// <summary>Supplies the synthetic secrets as if the environment held them.</summary>
    public static void Supply(IServiceCollection services) =>
        services.PostConfigure<ApnsSecrets>(secrets => ApnsSecrets.Read(secrets, name => Secrets().Variable(name)));

    public static ApnsSecrets Secrets() => new() { PrivateKey = KeyPem, KeyId = KeyId, TeamId = TeamId, Topic = Topic };

    private static string? Variable(this ApnsSecrets secrets, string name) => name switch
    {
        ApnsSecrets.PrivateKeyName => secrets.PrivateKey,
        ApnsSecrets.KeyIdName => secrets.KeyId,
        ApnsSecrets.TeamIdName => secrets.TeamId,
        ApnsSecrets.TopicName => secrets.Topic,
        _ => null,
    };
}
