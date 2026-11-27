// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VitalStream.Core.Entities;

namespace VitalStream.Core.Data.Configurations;

public sealed class QueuedWriteConfiguration : IEntityTypeConfiguration<QueuedWrite>
{
    public void Configure(EntityTypeBuilder<QueuedWrite> builder)
    {
        builder.ToTable("write_queue");
        builder.HasKey(e => e.Id);
        builder.HasIndex(e => new { e.CredentialId, e.IdempotencyKey }).IsUnique();
        builder.HasIndex(e => new { e.UserId, e.DeviceId, e.Status });
        builder.HasOne<Device>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.DeviceId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<ApiCredential>().WithMany()
            .HasForeignKey(e => new { e.UserId, e.CredentialId })
            .HasPrincipalKey(e => new { e.UserId, e.Id })
            .OnDelete(DeleteBehavior.NoAction);
    }
}
