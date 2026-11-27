// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>One epoch of a type group's key pair.</summary>
public sealed class GroupKey
{
    public Guid UserId { get; set; }

    public TypeGroup Group { get; set; }

    public int GroupEpoch { get; set; }

    public required byte[] PublicKey { get; set; }

    /// <summary>Private half, wrapped under the root key. Opaque here.</summary>
    public required byte[] WrappedPrivateKey { get; set; }
}
