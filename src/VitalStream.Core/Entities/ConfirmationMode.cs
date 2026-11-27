// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>When the phone must ask the user before applying a queued write.</summary>
public enum ConfirmationMode
{
    Auto,
    FirstUse,
    Every,
}
