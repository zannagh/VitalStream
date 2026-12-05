// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto.PhoneKeys;

namespace VitalStream.Authentication.PhoneKeys;

/// <summary>An account's newest phone-signed manifest, its pin, and the anchor that vouched for both.</summary>
public sealed record PhoneManifestHead(PhoneManifestRow Row, PhoneManifestPin Pin, PhoneAnchor Anchor)
{
    public override string ToString() => nameof(PhoneManifestHead);
}
