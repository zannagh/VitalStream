// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// One opened sample, as the display helpers and the shared vectors they are checked against take it.
/// <see cref="Payload"/> is whatever the uploading device sealed, so it is untrusted text; null when it could not be
/// opened, or was not tried because it is too large. Never prints its values.
/// </summary>
public sealed record DecryptedSample(long StartUs, long EndUs, string? Payload, bool Shortened, bool TooLarge = false, Guid Uuid = default)
{
    public override string ToString() => nameof(DecryptedSample);
}
