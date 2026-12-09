// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.CredentialGrants;

/// <summary>The management key that made a webhook, as the phone's list names it, and whether it is still in force.</summary>
internal sealed record Maker(string Name, bool Live)
{
    public override string ToString() => nameof(Maker);
}
