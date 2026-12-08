// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Passkeys;

/// <summary>One of the account's passkeys as the owner sees it: when it was added, and the start of its credential id.</summary>
public sealed record PasskeyListing(Guid Id, DateTimeOffset CreatedAt, string Hint)
{
    public override string ToString() => nameof(PasskeyListing);
}
