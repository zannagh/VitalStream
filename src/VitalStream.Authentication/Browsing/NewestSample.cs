// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>When the newest sample of a type starts, in microseconds, or null when there is none.</summary>
public sealed record NewestSample(long? StartUs);
