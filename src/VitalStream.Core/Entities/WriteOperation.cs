// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>What a queued write asks the phone to do in HealthKit.</summary>
public enum WriteOperation
{
    Create,
    Delete,
}
