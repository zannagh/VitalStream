// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Lifecycle of a queued write.</summary>
public enum WriteStatus
{
    Pending,
    Leased,
    Applied,
    Rejected,
    Expired,
}
