// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sealed;

/// <summary>
/// The browser's signed grant and the newest manifest that lists it, for the browser to check against its pin, and whether its
/// owner lets it keep a sealed cache.
/// </summary>
public sealed record SealedGrantView(byte[] Grant, byte[] Manifest, bool Cache);
