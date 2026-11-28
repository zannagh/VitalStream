// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>What an Argon2id job in the <see cref="KdfQueue"/> is for.</summary>
public enum KdfJob
{
    /// <summary>Unlocking an account that has its keys; may use every slot.</summary>
    Unlock,

    /// <summary>Making a new account's keys; may use at most <see cref="KdfQueue.SetupSlots"/>, so unlocks always have one.</summary>
    Setup,
}
