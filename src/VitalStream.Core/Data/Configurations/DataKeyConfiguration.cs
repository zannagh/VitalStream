// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class DataKeyConfiguration : IEntityTypeConfiguration<DataKey>
{
    public void Configure(EntityTypeBuilder<DataKey> builder)
    {
        builder.ToTable("data_keys");
        builder.HasKey(e => e.Id);

        // The group is part of the key that samples refer to, so all samples of a batch share the data key's group.
        builder.HasAlternateKey(e => new { e.UserId, e.Id, e.Group });
        builder.HasOne<GroupKey>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.Group, e.GroupEpoch })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
