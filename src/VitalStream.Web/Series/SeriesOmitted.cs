// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Series;

/// <summary>Samples that were read and are not in the series, by reason.</summary>
public sealed record SeriesOmitted(int Unreadable, int TooLarge, int NoNumber, int OtherUnit);
