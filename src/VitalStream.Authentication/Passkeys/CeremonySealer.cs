// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Microsoft.AspNetCore.DataProtection;

namespace VitalStream.Authentication.Passkeys;

/// <summary>
/// Keeps no ceremony state on the server: the options, the account to create and the grant are sealed (encrypted and
/// authenticated) into the handle the page holds, and bound to a random value in a short-lived cookie. A handle is
/// accepted once, for its own kind, within <see cref="Lifetime"/>, and only together with its cookie.
/// </summary>
/// <remarks>
/// The keys are ephemeral, held by this process: a restart only drops ceremonies in progress, which is all that is lost
/// with a lifetime of two minutes. That, and the spent list, is why the host runs as one replica.
/// </remarks>
public sealed class CeremonySealer(IDataProtector protector, SpentCeremonies spent, TimeProvider time)
{
    public const string Purpose = "VitalStream.Passkeys.Ceremony.v1";

    /// <summary>128 bits.</summary>
    public const int BindingBytes = 16;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    public SealedCeremony SealRegistration(RegistrationCeremony ceremony)
    {
        return Seal(CeremonyKind.Registration, ceremony.Options.ToJson(), ceremony.UserId, ceremony.Name, ceremony);
    }

    public SealedCeremony SealLogin(LoginCeremony ceremony)
    {
        return Seal(CeremonyKind.Login, ceremony.Options.ToJson(), Guid.Empty, name: null, registration: null);
    }

    /// <summary>Seals the creation of a further passkey for <see cref="RegistrationCeremony.UserId"/>, an existing account.</summary>
    public SealedCeremony SealAddition(RegistrationCeremony ceremony)
    {
        return Seal(CeremonyKind.AddPasskey, ceremony.Options.ToJson(), ceremony.UserId, ceremony.Name, ceremony);
    }

    /// <summary>Opens a further passkey's ceremony; a new account's never opens here, nor this one as a new account's.</summary>
    public RegistrationCeremony? OpenAddition(string? handle, string? binding) => OpenCreation(CeremonyKind.AddPasskey, handle, binding);

    public RegistrationCeremony? OpenRegistration(string? handle, string? binding) => OpenCreation(CeremonyKind.Registration, handle, binding);

    public LoginCeremony? OpenLogin(string? handle, string? binding)
    {
        var state = Open(CeremonyKind.Login, handle, binding);
        return state is null ? null : new LoginCeremony(AssertionOptions.FromJson(state.OptionsJson));
    }

    private RegistrationCeremony? OpenCreation(CeremonyKind kind, string? handle, string? binding)
    {
        var state = Open(kind, handle, binding);
        return state?.Name is null
            ? null
            : new RegistrationCeremony(
                CredentialCreateOptions.FromJson(state.OptionsJson),
                state.UserId,
                state.Name,
                state.Grant,
                state.GrantHash);
    }

    private SealedCeremony Seal(
        CeremonyKind kind,
        string optionsJson,
        Guid userId,
        string? name,
        RegistrationCeremony? registration)
    {
        var binding = SecretTokens.New(BindingBytes);
        var state = new CeremonyState(
            kind,
            Guid.NewGuid(),
            binding,
            time.GetUtcNow() + Lifetime,
            optionsJson,
            userId,
            name,
            registration?.Grant,
            registration?.GrantHash);
        var handle = protector.Protect(JsonSerializer.Serialize(state));
        return new SealedCeremony(handle, binding);
    }

    private CeremonyState? Open(CeremonyKind kind, string? handle, string? binding)
    {
        if (string.IsNullOrEmpty(handle) || handle.Length > 16_384 || string.IsNullOrEmpty(binding))
        {
            return null;
        }

        CeremonyState? state;
        try
        {
            state = JsonSerializer.Deserialize<CeremonyState>(protector.Unprotect(handle));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return null;
        }

        var bound = state is not null &&
                    CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state.Binding), Encoding.UTF8.GetBytes(binding));
        if (!bound || state!.Kind != kind || time.GetUtcNow() >= state.ExpiresAt)
        {
            return null;
        }

        return spent.TrySpend(state.Id, state.ExpiresAt) ? state : null;
    }
}
