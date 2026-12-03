// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Maps;

/// <summary>Settings under <c>VitalStream:Map</c>: the background of the location map. Off unless a tile source is set.</summary>
public sealed class MapOptions
{
    public const string SectionName = "VitalStream:Map";

    /// <summary>
    /// An https address of map tiles with <c>{z}</c>, <c>{x}</c> and <c>{y}</c> in its path, such as
    /// <c>https://tile.openstreetmap.org/{z}/{x}/{y}.png</c>. Empty (the default): no tiles are requested from anyone.
    /// Viewers' browsers fetch the tiles, so that host sees their address and which areas they look at.
    /// </summary>
    public string? TileUrl { get; set; }

    /// <summary>The credit to show on the map; required for any tile host other than OpenStreetMap's.</summary>
    public string? Attribution { get; set; }
}
