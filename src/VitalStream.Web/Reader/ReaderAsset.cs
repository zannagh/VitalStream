// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Reader;

/// <summary>One built reader file: where it is served and its <c>sha384-…</c> integrity.</summary>
public sealed record ReaderAsset(string Path, string Integrity);
