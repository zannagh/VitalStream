// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>Marks the pages that draw the location map: only their policy allows images from the tile source.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ShowsMapAttribute : Attribute;
