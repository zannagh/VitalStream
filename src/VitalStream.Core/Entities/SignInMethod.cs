// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>How a session signed in. Sessions from before this was recorded are <see cref="Unknown"/>.</summary>
public enum SignInMethod
{
    Unknown,
    Passkey,
    Apple,
}
