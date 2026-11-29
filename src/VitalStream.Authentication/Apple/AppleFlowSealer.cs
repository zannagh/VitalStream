// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using VitalStream.Authentication.Passkeys;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Seals <see cref="AppleFlow"/> into the correlation cookie with the persistent Apple key ring (so a restart in the
/// middle of a round trip does not break it) and opens it at the callback. A flow opens only with the <c>state</c> it
/// was started with (compared in constant time), for this provider, before it expires, and only once.
/// </summary>
/// <remarks>
/// The spent list is in memory: after a restart, a callback could be presented again within the lifetime. It would
/// still need the same browser's cookie and an unused authorization code, which Apple accepts once.
/// </remarks>
public sealed class AppleFlowSealer(IDataProtector protector, SpentCeremonies spent, TimeProvider time)
{
    public const string Purpose = "VitalStream.Apple.Flow.v1";

    public const string ProviderName = "apple";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private const int MaxSealedLength = 4096;

    /// <summary>The nonce sent to Apple for a raw nonce: lowercase hex SHA-256, so the raw value never leaves the cookie.</summary>
    public static string NonceFor(string rawNonce) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawNonce)));

    /// <summary>A new flow and its sealed cookie value.</summary>
    public (AppleFlow Flow, string Sealed) Start(AppleIntent intent, Guid? userId, byte[]? sessionHash, byte[]? previousSessionHash)
    {
        var flow = new AppleFlow(
            Guid.NewGuid(),
            ProviderName,
            SecretTokens.New(32),
            SecretTokens.New(32),
            intent,
            userId,
            sessionHash,
            previousSessionHash,
            time.GetUtcNow() + Lifetime);
        return (flow, protector.Protect(JsonSerializer.Serialize(flow)));
    }

    /// <summary>The flow sealed in <paramref name="sealedFlow"/> if <paramref name="state"/> is its state; else null.</summary>
    public AppleFlow? Open(string? sealedFlow, string? state)
    {
        if (string.IsNullOrEmpty(sealedFlow) || sealedFlow.Length > MaxSealedLength || string.IsNullOrEmpty(state) || state.Length > 256)
        {
            return null;
        }

        AppleFlow? flow;
        try
        {
            flow = JsonSerializer.Deserialize<AppleFlow>(protector.Unprotect(sealedFlow));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }

        if (flow is null || flow.Provider != ProviderName || time.GetUtcNow() >= flow.ExpiresAt ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(flow.State), Encoding.UTF8.GetBytes(state)))
        {
            return null;
        }

        return spent.TrySpend(flow.Id, flow.ExpiresAt) ? flow : null;
    }
}
