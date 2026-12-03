// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Web.Maps;

/// <summary>What the location map is drawn on: a tile source, or a plain background when <see cref="Tiles"/> is null.</summary>
public sealed class MapBackground
{
    public MapBackground(IOptions<MapOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        Tiles = TileSource.TryParse(options.Value.TileUrl, out var source) ? source : null;
        Attribution = options.Value.Attribution;
    }

    public TileSource? Tiles { get; }

    /// <summary>The credit for tiles of a host other than OpenStreetMap's.</summary>
    public string? Attribution { get; }
}
