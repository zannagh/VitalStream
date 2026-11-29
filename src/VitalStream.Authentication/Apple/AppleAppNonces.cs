// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using VitalStream.Authentication.Passkeys;

namespace VitalStream.Authentication.Apple;

/// <summary>
/// Nonces for the iOS app's native Sign in with Apple. The app asks for one, sets it on its Apple request, and sends the
/// identity token back with the handle; the token's nonce must equal the handle's. Handles are sealed with an ephemeral
/// key (a restart voids them), live <see cref="Lifetime"/> and work once.
/// </summary>
public sealed class AppleAppNonces(IDataProtector protector, SpentCeremonies spent, TimeProvider time)
{
    public const string Purpose = "VitalStream.Apple.AppNonce.v1";

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    /// <summary>A new nonce, and the handle that redeems it.</summary>
    public (string Nonce, string Handle) Issue()
    {
        var state = new AppleAppNonce(Guid.NewGuid(), SecretTokens.New(32), time.GetUtcNow() + Lifetime);
        return (state.Nonce, protector.Protect(JsonSerializer.Serialize(state)));
    }

    /// <summary>The nonce behind <paramref name="handle"/>, once; null if it is forged, expired or spent.</summary>
    public string? Redeem(string? handle)
    {
        if (string.IsNullOrEmpty(handle) || handle.Length > 2048)
        {
            return null;
        }

        AppleAppNonce? state;
        try
        {
            state = JsonSerializer.Deserialize<AppleAppNonce>(protector.Unprotect(handle));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }

        return state is not null && time.GetUtcNow() < state.ExpiresAt && spent.TrySpend(state.Id, state.ExpiresAt) ? state.Nonce : null;
    }
}
