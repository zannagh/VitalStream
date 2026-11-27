// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>The data key of one upload batch, sealed to a group key. All byte fields are opaque here.</summary>
public sealed class DataKey
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public TypeGroup Group { get; set; }

    public int GroupEpoch { get; set; }

    public required byte[] HpkeEnc { get; set; }

    public required byte[] WrappedDek { get; set; }

    public required byte[] CommitTag { get; set; }
}
