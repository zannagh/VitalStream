// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client.Api;

/// <summary>A readable type that has samples, with its earliest start, latest end and newest sample's start in microseconds.</summary>
public sealed record TypeSpan(string Type, string Group, long EarliestStartUs, long LatestEndUs, long LatestStartUs);
