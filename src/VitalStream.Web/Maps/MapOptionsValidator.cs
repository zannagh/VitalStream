// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Web.Maps;

/// <summary>Stops the start on a tile source that is not what it should be, rather than loosening the policy for it.</summary>
public sealed class MapOptionsValidator : IValidateOptions<MapOptions>
{
    public const int MaxAttributionChars = 200;

    public ValidateOptionsResult Validate(string? name, MapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrEmpty(options.TileUrl))
        {
            return ValidateOptionsResult.Success;
        }

        if (!TileSource.TryParse(options.TileUrl, out var source))
        {
            return ValidateOptionsResult.Fail(
                "VitalStream:Map:TileUrl must be empty or an https address of one host with {z}, {x} and {y} in its path.");
        }

        if (options.Attribution is { Length: > MaxAttributionChars })
        {
            return ValidateOptionsResult.Fail($"VitalStream:Map:Attribution may hold at most {MaxAttributionChars} characters.");
        }

        return source!.IsOpenStreetMap || !string.IsNullOrWhiteSpace(options.Attribution)
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail("VitalStream:Map:Attribution is required for a tile host other than OpenStreetMap's.");
    }
}
