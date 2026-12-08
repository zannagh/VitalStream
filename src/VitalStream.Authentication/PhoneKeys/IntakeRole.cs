// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>Who hands the manifest intake a run, which decides the phone and freeze rules.</summary>
public enum IntakeRole
{
    /// <summary>The pinned phone: a change of keys or phone only from it, and not while frozen.</summary>
    Phone,

    /// <summary>A recovery after its wait: from no phone, through a freeze (it proved the code).</summary>
    Recovery,

    /// <summary>The new phone of a move from the pinned one, which co-signed it; not while frozen.</summary>
    Successor,
}
