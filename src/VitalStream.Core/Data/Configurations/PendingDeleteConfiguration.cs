// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class PendingDeleteConfiguration : IEntityTypeConfiguration<PendingDelete>
{
    public void Configure(EntityTypeBuilder<PendingDelete> builder)
    {
        builder.ToTable("pending_deletes");
        builder.HasKey(e => new { e.DeviceId, e.SampleUuid });
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DeviceId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Sample>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.SampleUuid })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
