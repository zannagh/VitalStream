// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Keys;

/// <summary>The owner's freeze of the phone keys, kept in the anchor file so that nobody who can only write the database lifts it.</summary>
public sealed partial class ManifestAnchors
{
    /// <summary>Freezes changes of the phone or recovery until <paramref name="until"/>; a later freeze only lengthens it.</summary>
    public void FreezePhoneKeys(Guid userId, DateTimeOffset until) =>
        ChangeOrAdd(userId, entry => entry.PhoneFrozenUntil is not { } current || current < until, entry => entry.PhoneFrozenUntil = until);

    /// <summary>Until when the phone keys are frozen; null when they are not.</summary>
    public DateTimeOffset? PhoneFrozenUntil(Guid userId, DateTimeOffset now)
    {
        lock (gate)
        {
            return Load().GetValueOrDefault(userId)?.PhoneFrozenUntil is { } until && until > now ? until : null;
        }
    }
}
