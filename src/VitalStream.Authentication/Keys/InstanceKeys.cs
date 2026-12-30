// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using NSec.Cryptography;
using VitalStream.Crypto.Keys;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The instance's pepper and queue-signing key (QSK), read once from <see cref="InstanceKeyOptions.File"/>. The file has
/// three lines, <c>pepper-id=&lt;printable id&gt;</c>, <c>pepper=&lt;base64 of 32 bytes&gt;</c> and
/// <c>qsk=&lt;base64 of the 32-byte Ed25519 seed&gt;</c>. The QSK's private half stays in a libsodium key in this
/// process; only its public half is written anywhere (into manifests). Refusals never repeat the file's content.
/// </summary>
public sealed class InstanceKeys : IDisposable
{
    private const string Refused = "VitalStream:Keys:File must name a readable file with the lines pepper-id=, pepper= and qsk= (see docs/hosting.md#instance-keys).";

    private InstanceKeys(Pepper pepper, Key queueSigningKey)
    {
        Pepper = pepper;
        QueueSigningKey = queueSigningKey;
        QueueSigningPublicKey = SigningKeys.PublicKeyBytes(queueSigningKey);
    }

    public Pepper Pepper { get; }

    /// <summary>Gets the QSK. Only write-queue signing (a later feature) may use its private half.</summary>
    public Key QueueSigningKey { get; }

    public byte[] QueueSigningPublicKey { get; }

    /// <summary>Reads the key file at <paramref name="path"/>.</summary>
    /// <exception cref="OptionsValidationException">The file is missing or malformed.</exception>
    public static InstanceKeys Load(string path)
    {
        Dictionary<string, string> values;
        try
        {
            values = File.ReadAllLines(path)
                .Where(line => line.Length > 0)
                .Select(line => line.Split('=', 2))
                .ToDictionary(pair => pair[0].Trim(), pair => pair.Length == 2 ? pair[1].Trim() : string.Empty, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw Refusal();
        }

        if (values.Count != 3 || !values.TryGetValue("pepper-id", out var id)
            || !values.TryGetValue("pepper", out var pepper) || !values.TryGetValue("qsk", out var qsk))
        {
            throw Refusal();
        }

        return FromValues(id, pepper, qsk);
    }

    public void Dispose()
    {
        Pepper.Dispose();
        QueueSigningKey.Dispose();
    }

    public override string ToString() => nameof(InstanceKeys);

    private static InstanceKeys FromValues(string id, string pepperText, string qskText)
    {
        var pepper = new byte[Pepper.Size];
        var seed = new byte[SigningKeys.SeedSize];
        try
        {
            if (!Convert.TryFromBase64String(pepperText, pepper, out var pepperLength) || pepperLength != Pepper.Size
                || !Convert.TryFromBase64String(qskText, seed, out var seedLength) || seedLength != SigningKeys.SeedSize
                || id.Length == 0 || id.Any(c => c < '!' || c > '~'))
            {
                throw Refusal();
            }

            return new InstanceKeys(Pepper.FromBytes(id, pepper), SigningKeys.FromSeed(seed));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pepper);
            CryptographicOperations.ZeroMemory(seed);
        }
    }

    private static OptionsValidationException Refusal() =>
        new(nameof(InstanceKeyOptions), typeof(InstanceKeyOptions), [Refused]);
}
