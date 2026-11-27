// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data;

/// <summary>Declares which property names the owner of a row, and checks pending changes against it.</summary>
public static class OwnershipModel
{
    /// <summary>Model annotation holding the name of an entity's owner property.</summary>
    public const string OwnerAnnotation = "VitalStream:OwnerProperty";

    /// <summary>
    /// Makes an entity user-owned: adds the query filter, puts the owner into the WHERE clause of updates and deletes,
    /// and deletes the rows together with the account.
    /// </summary>
    /// <typeparam name="T">The entity type.</typeparam>
    public static void OwnedBy<T>(this EntityTypeBuilder<T> builder, string ownerProperty, Expression<Func<T, bool>> filter)
        where T : class
    {
        builder.HasQueryFilter(filter);
        builder.HasAnnotation(OwnerAnnotation, ownerProperty);

        if (typeof(T) == typeof(User))
        {
            return;
        }

        var property = builder.Property(ownerProperty).Metadata;
        if (!property.IsPrimaryKey())
        {
            property.IsConcurrencyToken = true;
        }

        builder.HasOne<User>().WithMany().HasForeignKey(ownerProperty).OnDelete(DeleteBehavior.Cascade);
    }

    /// <summary>
    /// Throws unless every pending change is to a row owned by <paramref name="userId"/>, both before and after it.
    /// Without a user, only rows that have no owner (the setup token) can be written.
    /// </summary>
    public static void EnsureOwnedChanges(this ChangeTracker changeTracker, Guid? userId)
    {
        var changes = changeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);

        foreach (var entry in changes)
        {
            // An entity type without a declared owner is refused as well: forgetting OwnedBy must not open a hole.
            if (entry.Metadata.FindAnnotation(OwnerAnnotation)?.Value is not string ownerProperty)
            {
                throw new CrossUserWriteException(entry.Metadata.ClrType.Name);
            }

            var owner = entry.Property(ownerProperty);
            var movedFromOther = entry.State != EntityState.Added && (Guid?)owner.OriginalValue != userId;
            if (movedFromOther || (Guid?)owner.CurrentValue != userId)
            {
                throw new CrossUserWriteException(entry.Metadata.ClrType.Name);
            }
        }
    }
}
