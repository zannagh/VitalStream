// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;

namespace VitalStream.Web.Maps;

/// <summary>Registers the location map's settings.</summary>
public static class MapSetup
{
    public static void AddVitalStreamMap(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IValidateOptions<MapOptions>, MapOptionsValidator>();
        builder.Services.AddOptions<MapOptions>().BindConfiguration(MapOptions.SectionName).ValidateOnStart();
        builder.Services.AddSingleton<MapBackground>();
    }
}
