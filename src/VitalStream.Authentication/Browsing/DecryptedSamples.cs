// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>The newest matching samples in time order; <see cref="MoreExist"/> when older ones were left out.</summary>
public sealed record DecryptedSamples(IReadOnlyList<DecryptedSample> Samples, bool MoreExist)
{
    public override string ToString() => nameof(DecryptedSamples);
}
