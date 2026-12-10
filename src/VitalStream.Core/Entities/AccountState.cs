// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>How far an account's setup has come.</summary>
public enum AccountState
{
    /// <summary>Set up: every account made before phone keys at setup, and every one whose setup finished.</summary>
    Ready,

    /// <summary>Made with a passkey and set to phone keys, but no phone has enrolled with a setup code yet.</summary>
    AwaitingPhone,

    /// <summary>A phone enrolled with a setup code; its first manifest is not stored yet.</summary>
    PhonePaired,
}
