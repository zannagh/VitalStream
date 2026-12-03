// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>Whether a series read may start.</summary>
public enum SeriesStart
{
    Granted,

    /// <summary>The account already runs <see cref="SeriesGate.PerAccount"/> reads.</summary>
    AccountBusy,

    /// <summary>The server already runs <see cref="SeriesGate.Total"/> reads.</summary>
    ServerBusy,
}
