// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Safety tier of the written type. Blocked types never reach the queue, so they have no value.</summary>
public enum WriteTier
{
    Standard,
    Restricted,
}
