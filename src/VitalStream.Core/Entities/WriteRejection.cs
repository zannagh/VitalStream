// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Why a phone did not apply a queued write.</summary>
public enum WriteRejection
{
    /// <summary>The owner said no on the phone.</summary>
    Declined,

    /// <summary>The signature did not verify against the pinned queue-signing key, or the item was not for this phone.</summary>
    BadSignature,

    /// <summary>The type is not on the phone's allow-list, or the item claimed a weaker tier or confirmation than the phone's table.</summary>
    NotAllowed,

    /// <summary>For a delete: the target sample is gone or was not written by this credential.</summary>
    TargetMismatch,

    /// <summary>HealthKit refused or failed the write.</summary>
    Failed,

    /// <summary>The owner muted the consumer on the phone while the write was waiting.</summary>
    Muted,
}
