// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class UploadDayConfiguration : IEntityTypeConfiguration<UploadDay>
{
    public void Configure(EntityTypeBuilder<UploadDay> builder)
    {
        builder.ToTable("upload_days");
        builder.HasKey(e => new { e.UserId, e.DeviceId, e.Day });
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DeviceId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
