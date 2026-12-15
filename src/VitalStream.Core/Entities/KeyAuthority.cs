// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Who makes and holds an account's keys.</summary>
public enum KeyAuthority
{
    /// <summary>The server makes the keys and signs the manifest (accounts from before phone keys, and those that have not opted in).</summary>
    Server,

    /// <summary>
    /// The phone makes and holds the keys and signs the manifest (docs/phone-keys.md). New accounts are created with this,
    /// and an account may opt in later.
    /// </summary>
    Phone,
}
