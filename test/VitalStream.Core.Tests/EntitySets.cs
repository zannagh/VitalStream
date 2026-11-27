// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using VitalStream.Core.Data;

namespace VitalStream.Core.Tests;

/// <summary>Reads any entity type of the model, so that new tables are covered by the isolation tests automatically.</summary>
public static class EntitySets
{
    /// <summary>The owner ids of all rows of one table that a query on this context returns.</summary>
    public static Task<List<Guid?>> OwnersAsync(VitalStreamDbContext context, IEntityType entityType, bool unfiltered = false)
    {
        var method = typeof(EntitySets).GetMethod(nameof(ReadOwnersAsync), BindingFlags.NonPublic | BindingFlags.Static)!;
        var ownerProperty = (string)entityType.FindAnnotation(OwnershipModel.OwnerAnnotation)!.Value!;
        return (Task<List<Guid?>>)method.MakeGenericMethod(entityType.ClrType)
            .Invoke(null, [context, ownerProperty, unfiltered])!;
    }

    private static async Task<List<Guid?>> ReadOwnersAsync<T>(VitalStreamDbContext context, string ownerProperty, bool unfiltered)
        where T : class
    {
        var query = context.Set<T>().AsNoTracking();
        var rows = await (unfiltered ? query.IgnoreQueryFilters() : query).ToListAsync();
        return rows.Select(row => (Guid?)typeof(T).GetProperty(ownerProperty)!.GetValue(row)).ToList();
    }
}
