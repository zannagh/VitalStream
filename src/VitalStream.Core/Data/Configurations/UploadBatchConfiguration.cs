// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class UploadBatchConfiguration : IEntityTypeConfiguration<UploadBatch>
{
    public void Configure(EntityTypeBuilder<UploadBatch> builder)
    {
        builder.ToTable("upload_batches");
        builder.HasKey(e => new { e.DeviceId, e.BatchId });
        builder.Property(e => e.ResultCounts).HasColumnType("jsonb");
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DeviceId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
