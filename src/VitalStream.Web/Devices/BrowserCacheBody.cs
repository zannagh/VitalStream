// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Devices;

/// <summary>The owner's setting for one browser reader: whether it may keep a sealed cache in its browser.</summary>
public sealed record BrowserCacheBody(bool? On);
