// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Core.Entities;

namespace VitalStream.Authentication.Writes;

/// <summary>A phone's report on one write: applied (with the new sample's UUID for a create), or rejected and why.</summary>
public sealed record WriteAck(bool Applied, Guid? SampleUuid, WriteRejection? Rejection)
{
    public override string ToString() => nameof(WriteAck);
}
