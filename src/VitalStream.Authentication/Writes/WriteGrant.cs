// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Writes;

/// <summary>One credential in the write grant file: its account and when it was recorded.</summary>
public sealed class WriteGrant
{
    public Guid UserId { get; set; }

    public DateTimeOffset GrantedAt { get; set; }
}
