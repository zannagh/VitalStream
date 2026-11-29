// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Credentials;

/// <summary>How one requested write scope may be granted.</summary>
internal enum WriteGrant
{
    /// <summary>Unknown, blocked, or a group without standard types.</summary>
    Refused,

    /// <summary>A standard type, or a group (meaning its standard types).</summary>
    Standard,

    /// <summary>A restricted type; granted only with the owner's consent naming it.</summary>
    Restricted,
}
