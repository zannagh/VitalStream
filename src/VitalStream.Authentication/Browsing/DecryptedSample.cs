// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Browsing;

/// <summary>
/// One sample as read in an unlocked session. <see cref="Payload"/> is whatever the uploading device sealed, so it is
/// untrusted text; null when it could not be opened. Never prints its values.
/// </summary>
public sealed record DecryptedSample(long StartUs, long EndUs, string? Payload, bool Shortened)
{
    public override string ToString() => nameof(DecryptedSample);
}
