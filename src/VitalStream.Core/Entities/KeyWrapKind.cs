// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Which secret can open a key wrap: only an API credential is left (wraps from before phone keys).</summary>
public enum KeyWrapKind
{
    Credential,
}
