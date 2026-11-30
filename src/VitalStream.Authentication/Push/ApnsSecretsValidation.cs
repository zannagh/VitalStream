// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Push;

/// <summary>
/// With APNs enabled, the host does not start unless every secret is there and well formed: the key is a P-256 private
/// key, the key id and team id are ten letters or digits, the topic is a bundle id. Failures name the variable, never a
/// value.
/// </summary>
public sealed class ApnsSecretsValidation(IOptions<ApnsOptions> options) : IValidateOptions<ApnsSecrets>
{
    public ValidateOptionsResult Validate(string? name, ApnsSecrets secrets)
    {
        if (!options.Value.Enabled)
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();
        if (!IsP256PrivateKey(secrets.PrivateKey))
        {
            failures.Add(ApnsSecrets.PrivateKeyName + " must hold the PEM of the P-256 APNs key from Apple.");
        }

        if (!IsAppleId(secrets.KeyId))
        {
            failures.Add(ApnsSecrets.KeyIdName + " must be the ten-character key id.");
        }

        if (!IsAppleId(secrets.TeamId))
        {
            failures.Add(ApnsSecrets.TeamIdName + " must be the ten-character team id.");
        }

        if (secrets.Topic is not { Length: > 0 and <= 255 } topic || !topic.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
        {
            failures.Add(ApnsSecrets.TopicName + " must be the app's bundle id.");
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
