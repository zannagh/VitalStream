// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// With Sign in with Apple enabled, the host does not start unless every secret is there and well formed: the key is a
/// P-256 private key, the key id and team id are ten letters or digits. Failures name the variable, never a value.
/// </summary>
public sealed class AppleSecretsValidation(IOptions<AppleOptions> options) : IValidateOptions<AppleSecrets>
{
    public ValidateOptionsResult Validate(string? name, AppleSecrets secrets)
    {
        if (!options.Value.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        if (!IsP256PrivateKey(secrets.PrivateKey))
        {
            failures.Add(AppleSecrets.PrivateKeyName + " must hold the PEM of the P-256 key from Apple.");
        }

        if (!IsAppleId(secrets.KeyId))
        {
            failures.Add(AppleSecrets.KeyIdName + " must be the ten-character key id.");
        }

        if (!IsAppleId(secrets.TeamId))
        {
            failures.Add(AppleSecrets.TeamIdName + " must be the ten-character team id.");
        }

        if (string.IsNullOrWhiteSpace(secrets.ServicesId) || secrets.ServicesId.Length > 255)
        {
            failures.Add(AppleSecrets.ServicesIdName + " must name the Services ID.");
        }

        if (string.IsNullOrWhiteSpace(options.Value.AppBundleId))
        {
            failures.Add(AppleOptions.SectionName + ":AppBundleId must name the app's bundle id.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsAppleId(string? value) => value is { Length: 10 } && value.All(char.IsAsciiLetterOrDigit);

    private static bool IsP256PrivateKey(string? pem)
    {
        if (string.IsNullOrWhiteSpace(pem))
        {
            return false;
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem);
            var parameters = key.ExportParameters(includePrivateParameters: true);
            var isP256 = parameters.Curve.Oid.Value == ECCurve.NamedCurves.nistP256.Oid.Value;
            CryptographicOperations.ZeroMemory(parameters.D);
            return isP256;
        }
        catch (Exception exception) when (exception is ArgumentException or CryptographicException)
        {
            return false;
        }
    }
}
