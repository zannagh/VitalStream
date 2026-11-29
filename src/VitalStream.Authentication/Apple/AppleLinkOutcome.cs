// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Apple;

/// <summary>How linking an Apple account ended.</summary>
public enum AppleLinkOutcome
{
    Linked,

    /// <summary>This Apple account was already linked to this account; nothing changed.</summary>
    AlreadyLinked,

    /// <summary>This Apple account is linked to another account. It is never moved.</summary>
    SubjectTaken,

    /// <summary>This account already has another Apple account linked.</summary>
    AccountHasOther,
}
