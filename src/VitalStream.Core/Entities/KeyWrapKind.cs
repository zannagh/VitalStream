// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Which secret can open a key wrap.</summary>
public enum KeyWrapKind
{
    Passphrase,
    Recovery,
    Credential,
}
