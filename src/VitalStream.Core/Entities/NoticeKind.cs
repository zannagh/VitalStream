// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>A security event the account is told about in the app (there is no email in v1).</summary>
public enum NoticeKind
{
    PassphraseChanged,

    /// <summary>One group got a new key; <see cref="Notice.Group"/> names it.</summary>
    GroupRotated,

    /// <summary>The root, identity and group keys were replaced, signed by the previous identity key.</summary>
    KeysRotated,

    /// <summary>The recovery code was used to set a new passphrase.</summary>
    RecoveryUsed,

    /// <summary>Someone signed in to the account tried a recovery code that does not open it.</summary>
    RecoveryFailed,

    /// <summary>The instance's queue-signing key changed, and the key manifest lists the new one.</summary>
    QueueSigningKeyChanged,

    ResetRequested,

    ResetCancelled,

    /// <summary>A reset was carried out: the account's data and keys are gone.</summary>
    ResetDone,
}
