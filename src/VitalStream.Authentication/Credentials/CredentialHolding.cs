// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Credentials;

/// <summary>A live credential and its wrap of a group's previous epoch, as a group rotation finds them.</summary>
internal sealed record CredentialHolding(ApiCredential Credential, KeyWrap? Wrap)
{
    public override string ToString() => nameof(CredentialHolding);
}
