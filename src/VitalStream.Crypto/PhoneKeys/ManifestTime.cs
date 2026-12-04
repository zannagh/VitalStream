// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>The counter and signing time of an accepted manifest.</summary>
public sealed record ManifestTime(long Counter, long SignedAtMs);
