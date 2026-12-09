// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Why a reader or webhook key waits for the phone's re-approval (<see cref="ApiCredential.PausedAt"/>).</summary>
public enum CredentialPause
{
    /// <summary>The move to phone keys: its wraps held the server's group keys.</summary>
    Move,

    /// <summary>The phone changed its keys: the grant it signed is for the keys before.</summary>
    KeyChange,

    /// <summary>The phone dropped the grant from its manifest: the owner stopped this key on the phone.</summary>
    EndedByPhone,

    /// <summary>Made on the web for a phone-keyed account: it has no keys until the phone approves it.</summary>
    New,
}
