// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Who makes and holds an account's keys.</summary>
public enum KeyAuthority
{
    /// <summary>The server makes the keys and signs the manifest (every account today).</summary>
    Server,

    /// <summary>
    /// The phone makes and holds the keys and signs the manifest (docs/phone-keys.md). Only accounts that opted in; no way to
    /// opt in exists yet, so no account is moved here.
    /// </summary>
    Phone,
}
