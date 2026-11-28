// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using System.Text.Json.Nodes;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The Argon2id parameters of new passphrase wraps, and their stored form in <c>key_wraps.kdf</c>:
/// <c>{"alg":"argon2id","m_kib":…,"t":…,"p":…}</c>, or <c>{"alg":"hkdf-sha256"}</c> for a recovery wrap. The
/// target is <see cref="KdfParameters.Default"/> outside tests, and then <see cref="NeedsRewrap"/> is exactly
/// <see cref="KdfParameters.NeedsRewrap"/>.
/// </summary>
public sealed class KdfPolicy(KdfParameters target)
{
    public static readonly string RecoveryJson = new JsonObject { ["alg"] = KdfParameters.HkdfSha256 }.ToJsonString();

    public KdfPolicy()
        : this(KdfParameters.Default)
    {
    }

    public KdfParameters Target => target;

    public static string ToJson(KdfParameters parameters) => new JsonObject
    {
        ["alg"] = KdfParameters.Argon2id,
        ["m_kib"] = parameters.MemoryKib,
        ["t"] = parameters.Iterations,
        ["p"] = parameters.Parallelism,
    }.ToJsonString();

    /// <summary>The parameters of a stored passphrase wrap; null if the field is not exactly that shape.</summary>
    public static KdfParameters? FromJson(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o.Count != 4 || (string?)o["alg"] != KdfParameters.Argon2id)
            {
                return null;
            }

            return new KdfParameters((long)o["m_kib"]!, (long)o["t"]!, (int)o["p"]!);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or NullReferenceException)
        {
            return null;
        }
    }

    /// <summary>Whether a wrap that opened with <paramref name="stored"/> asks for less work than new wraps get.</summary>
    public bool NeedsRewrap(KdfParameters stored) =>
        stored.MemoryKib < target.MemoryKib || stored.Iterations < target.Iterations;
}
