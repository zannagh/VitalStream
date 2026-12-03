// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

/// <summary>What may be believed about a credential's (or webhook's) rows; only <see cref="Sound"/> may be given anything.</summary>
public enum KeyStanding
{
    /// <summary>The rows are this server's, and nothing outside the database speaks against them.</summary>
    Sound,

    /// <summary>The anchor file is lost, so nothing is known about revocations.</summary>
    AnchorLost,

    /// <summary>A row is not as this server wrote it.</summary>
    Tampered,

    /// <summary>It was revoked, its webhook was deleted, or its account was, whatever its row says.</summary>
    Ended,

    /// <summary>It came from a management key revoked as leaked: nothing is sealed to its public key again.</summary>
    Leaked,
}
