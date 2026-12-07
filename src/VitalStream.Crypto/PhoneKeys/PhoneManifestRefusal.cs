// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>Why a phone-signed manifest was refused. Shared test vectors fix which rule refuses which input.</summary>
public enum PhoneManifestRefusal
{
    /// <summary>Not well formed, not canonical, or a field breaks a rule.</summary>
    Malformed,

    /// <summary>The right label with a version this build does not know.</summary>
    UnknownVersion,

    /// <summary>A manifest in the server-key format where a phone-signed one is required.</summary>
    Downgrade,

    /// <summary>It names another account.</summary>
    WrongUser,

    /// <summary>It was signed more than one day ahead of the clock.</summary>
    ClockAhead,

    /// <summary>The identity key's signature is invalid.</summary>
    BadSignature,

    /// <summary>The previous identity key's signature over the key change is invalid.</summary>
    BadCrossSignature,

    /// <summary>At first use, the identity key is not the one the owner showed.</summary>
    FingerprintMismatch,

    /// <summary>Older than, or different from, what is already known at that counter.</summary>
    Rollback,

    /// <summary>One or more manifests in between are missing.</summary>
    Gap,

    /// <summary>It does not follow from the pinned manifest.</summary>
    BrokenChain,

    /// <summary>A group's epoch goes back, its key changes within an epoch, or it is kept where it must be new.</summary>
    GroupRollback,

    /// <summary>A key that was listed before is listed as a new one.</summary>
    KeyReuse,

    /// <summary>The phone or one of its keys changed without a key change.</summary>
    PhoneChanged,

    /// <summary>A time correction that is not checked as one, has nothing to correct, or changes more than the time.</summary>
    BadCorrection,

    /// <summary>More future-dated manifests than one correction may repair.</summary>
    RunTooLong,

    /// <summary>A routine rotation's co-signature is not the pinned phone's upload key's.</summary>
    BadCoSignature,
}
