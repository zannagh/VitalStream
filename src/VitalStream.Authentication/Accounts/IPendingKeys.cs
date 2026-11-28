// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>New keys made in memory that are saved only once the user re-typed the last group of their new recovery code.</summary>
public interface IPendingKeys : IDisposable
{
    Guid UserId { get; }

    /// <summary>Gets the wrong answers so far; the keys are dropped after a few.</summary>
    int FailedConfirmations { get; }

    bool ConfirmLastGroup(string? typed);
}
