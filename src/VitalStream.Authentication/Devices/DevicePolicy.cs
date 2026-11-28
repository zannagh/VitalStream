// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

/// <summary>Lifetimes and limits of pairing codes and device credentials.</summary>
public static class DevicePolicy
{
    /// <summary>128 bits.</summary>
    public const int PairingCodeBytes = 16;

    /// <summary>Unused pairing codes an account may hold at once.</summary>
    public const int MaxLivePairingCodes = 5;

    /// <summary>Enrolled (not unpaired) devices an account may have.</summary>
    public const int MaxDevices = 10;

    /// <summary>Longest model or OS version text a phone may report.</summary>
    public const int MaxTextLength = 64;

    public static readonly TimeSpan PairingCodeLifetime = TimeSpan.FromMinutes(10);

    /// <summary>A device credential not rotated for this long stops working; every promotion starts it again.</summary>
    public static readonly TimeSpan CredentialLifetime = TimeSpan.FromDays(30);

    /// <summary>How long a just-replaced secret is still accepted, for requests that were in flight when it was replaced.</summary>
    public static readonly TimeSpan RetiredGrace = TimeSpan.FromMinutes(10);

    /// <summary>Whether a phone-reported text (model, OS version) is short printable ASCII.</summary>
    public static bool IsDeviceText(string? text) =>
        !string.IsNullOrEmpty(text) && text.Length <= MaxTextLength && text.All(c => c is >= ' ' and <= '~');
}
