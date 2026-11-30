// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Export;

/// <summary>Whether an export may start (<see cref="ExportSlots.TryBegin"/>).</summary>
public enum ExportStart
{
    Granted,

    /// <summary>Another export of the account is running.</summary>
    Busy,

    /// <summary>The account started <see cref="ExportOptions.DailyExports"/> exports this UTC day already.</summary>
    DailyLimit,
}
