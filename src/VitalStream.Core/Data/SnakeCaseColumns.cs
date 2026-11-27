// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace VitalStream.Core.Data;

/// <summary>Names every column in snake_case, the usual Postgres style.</summary>
public static partial class SnakeCaseColumns
{
    public static void UseSnakeCaseColumns(this ModelBuilder modelBuilder)
    {
        var properties = modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties());
        foreach (var property in properties)
        {
            property.SetColumnName(WordBoundary().Replace(property.Name, "_").ToLowerInvariant());
        }
    }

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex WordBoundary();
}
