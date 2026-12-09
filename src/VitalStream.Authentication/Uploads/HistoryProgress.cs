// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>A data group's records on a phone-keyed account: how many are under the phone's newest keys, how many still from before.</summary>
public sealed record HistoryProgress(string Group, int Current, int Older)
{
    public override string ToString() => $"{Group}: {Current} current, {Older} older";
}
